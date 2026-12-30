using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Learning;

/// <param name="Path">The page it begins with, inside the package.</param>
public sealed record PackageUnit(string Id, string Title, string Path);

/// <summary>A training that was made with another program and bought or exported as SCORM 1.2 or 2004. Its file has a name only; the content is in the parts.</summary>
public sealed class Package(Guid fileId, string title, bool is2004, List<PackageUnit> units) : TenantEntity
{
    public Guid FileId { get; private set; } = fileId;
    public string Title { get; private set; } = title;
    public bool Is2004 { get; private set; } = is2004;
    public List<PackageUnit> Units { get; private set; } = units;
}

/// <summary>One file inside a package, unpacked, so that a video in it can be read from any place.</summary>
public sealed class PackagePart(Guid packageId, string path, Guid fileId) : TenantEntity, INotAudited
{
    public Guid PackageId { get; private set; } = packageId;
    public string Path { get; private set; } = path;
    public Guid FileId { get; private set; } = fileId;
}

/// <summary>What a package remembers about one learner: how far they got, their answers and the result.</summary>
public sealed class PackageState(Guid enrolmentId, Guid itemId, string unitId) : TenantEntity, INotAudited
{
    public Guid EnrolmentId { get; private set; } = enrolmentId;
    public Guid ItemId { get; private set; } = itemId;
    public string UnitId { get; private set; } = unitId;
    [Sensitive] public string Data { get; internal set; } = "{}";
    public bool IsDone { get; internal set; }
    public decimal? Score { get; internal set; }
}

public sealed record PackageReport(string UnitId, Dictionary<string, string>? Data);

/// <summary>
/// Takes SCORM packages apart and plays them. Their pages are somebody else's program, so they run in a closed frame of the browser
/// that cannot reach this application, and talk to it only through messages.
/// </summary>
public sealed class PackageService(HrmsDbContext db, ICurrentUser user, FileStore files, IDataProtectionProvider protection, IEmployeeDirectory employees)
{
    public const string Zip = "application/zip";
    private const int MaxParts = 5000;
    private const long MaxUnpacked = 1024L * 1024 * 1024;
    private const int MaxState = 200_000;
    private static readonly FileExtensionContentTypeProvider Types = new();

    public static DomainException Wrong() => new("training.package", "This is not a SCORM package that can be read. Choose the ZIP file with imsmanifest.xml in it, up to 300 MB.");

    public async Task<StoredFile> AddAsync(IFormFile file, CancellationToken ct)
    {
        if (file.Length is 0 or > FileStore.MaxContent || !file.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            throw Wrong();
        await using var source = file.OpenReadStream();
        ZipArchive zip;
        try
        {
            zip = new ZipArchive(source);
            if (zip.Entries.Count > MaxParts || zip.Entries.Sum(e => e.Length) > MaxUnpacked)
                throw Wrong();
        }
        catch (InvalidDataException)
        {
            throw Wrong();
        }
        using (zip)
        {
            var (title, is2004, units) = ReadManifest(zip);
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var stored = new StoredFile(Path.GetFileName(file.FileName) is { Length: <= 200 } name ? name : "package.zip", Zip, file.Length, null, user.DisplayName);
            db.Add(stored);
            var package = new Package(stored.Id, title, is2004, units);
            db.Add(package);
            await db.SaveChangesAsync(ct);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var left = MaxUnpacked;
            foreach (var entry in zip.Entries.Where(e => e.Length > 0))
            {
                var path = Clean(entry.FullName);
                if (path is null || !seen.Add(path))
                    continue;
                await using var content = entry.Open();
                // What the entry says about its size may be a lie, so the pieces are counted while they come.
                var part = await files.StoreAsync(Words.Cut(entry.Name, 200), TypeOf(path), entry.Length, content, left, ct) ?? throw Wrong();
                left -= part.Length;
                db.Add(new PackagePart(package.Id, path, part.Id));
                await db.SaveChangesAsync(ct);
            }
            await transaction.CommitAsync(ct);
            return stored;
        }
    }

    private static string TypeOf(string path) => Types.TryGetContentType(path, out var type) ? type : "application/octet-stream";

    /// <summary>Null for a path that leads out of the package.</summary>
    private static string? Clean(string path)
    {
        var parts = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        var clean = string.Join('/', parts.Where(p => p != "."));
        return parts.Contains("..") || clean.Length is 0 or > 400 ? null : clean;
    }

    private static (string Title, bool Is2004, List<PackageUnit> Units) ReadManifest(ZipArchive zip)
    {
        if (zip.Entries.FirstOrDefault(e => Clean(e.FullName)?.Equals("imsmanifest.xml", StringComparison.OrdinalIgnoreCase) == true) is not { Length: < 10_000_000 } entry)
            throw Wrong();
        XElement root;
        try
        {
            using var stream = entry.Open();
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 10_000_000 });
            root = XElement.Load(reader);
        }
        catch (Exception e) when (e is XmlException or InvalidDataException)
        {
            throw Wrong();
        }
        // The names of the namespaces differ between the versions, the names of the elements do not.
        static IEnumerable<XElement> All(XElement from, string name) => from.Descendants().Where(e => e.Name.LocalName == name);
        static string? Of(XElement from, string name) => from.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;
        var resources = All(root, "resource").Where(r => Of(r, "identifier") is not null).GroupBy(r => Of(r, "identifier")!).ToDictionary(g => g.Key, g => g.First());
        var organizations = All(root, "organization").ToList();
        var chosen = organizations.FirstOrDefault(o => Of(o, "identifier") == All(root, "organizations").Select(x => Of(x, "default")).FirstOrDefault()) ?? organizations.FirstOrDefault();
        var units = new List<PackageUnit>();
        foreach (var item in chosen is null ? [] : All(chosen, "item"))
        {
            if (Of(item, "identifierref") is not { } reference || !resources.TryGetValue(reference, out var resource) || Of(resource, "href") is not { } href)
                continue;
            var address = Base(root) + Base(resource.Parent) + Base(resource) + href + Of(item, "parameters");
            units.Add(new(Words.Cut(Of(item, "identifier") ?? $"unit{units.Count + 1}", 200), Words.Cut(item.Elements().FirstOrDefault(e => e.Name.LocalName == "title")?.Value.Trim() is { Length: > 0 } t ? t : $"{units.Count + 1}", 200), address));
        }
        if (units.Count is 0 or > 200 || units.DistinctBy(u => u.Id).Count() != units.Count || units.Any(u => Clean(PathOnly(u.Path)) is not { } p || zip.Entries.All(e => !p.Equals(Clean(e.FullName), StringComparison.OrdinalIgnoreCase))))
            throw Wrong();
        var schema = All(root, "schemaversion").FirstOrDefault()?.Value ?? "";
        return (Words.Cut(chosen!.Elements().FirstOrDefault(e => e.Name.LocalName == "title")?.Value.Trim() ?? "SCORM", 200), !schema.Contains("1.2"), units);

        static string Base(XElement? of) => of?.Attribute(XNamespace.Xml + "base")?.Value ?? "";
    }

    private static string PathOnly(string address) => Uri.UnescapeDataString(address.Split('?', '#')[0]);

    // The frame cannot send who is signed in, so its address holds a proof: which package, and for whom it keeps the results.

    private sealed record Ticket(Guid PackageId, string UnitId, Guid? EnrolmentId, Guid? ItemId, string Learner, string LearnerId);

    private ITimeLimitedDataProtector Protector => protection.CreateProtector("Hrms.Learning.Packages", user.TenantId).ToTimeLimitedDataProtector();

    /// <summary>The parts of a package with the address of each one. Without an enrolment nothing is kept: a trainer has a look.</summary>
    public async Task<object> PlayAsync(Guid fileId, Guid? enrolmentId, Guid? itemId, CancellationToken ct)
    {
        var package = await db.Set<Package>().AsNoTracking().SingleOrDefaultAsync(p => p.FileId == fileId, ct) ?? throw new NotFoundException("Package");
        var states = await db.Set<PackageState>().AsNoTracking().Where(s => s.EnrolmentId == enrolmentId && s.ItemId == itemId).ToDictionaryAsync(s => s.UnitId, ct);
        var number = user.EmploymentId is { } me ? (await employees.EveryoneAsync(ct)).FirstOrDefault(p => p.Id == me)?.EmployeeNo : null;
        return new
        {
            package.Title,
            Units = package.Units.Select(u =>
            {
                var ticket = Protector.Protect(JsonSerializer.Serialize(new Ticket(package.Id, u.Id, enrolmentId, itemId, user.DisplayName, number ?? "")), TimeSpan.FromHours(12));
                return new
                {
                    u.Id, u.Title, IsDone = states.GetValueOrDefault(u.Id)?.IsDone ?? false, states.GetValueOrDefault(u.Id)?.Score, Ticket = ticket,
                    Url = $"/api/v1/public-training/{user.TenantId}/package/{ticket}/{u.Path}",
                };
            }),
        };
    }

    /// <summary>The caller has checked that the enrolment is the learner's own and that this item is a package of it, and saves.</summary>
    public async Task KeepAsync(Guid enrolmentId, Item item, PackageReport report, CancellationToken ct)
    {
        var package = await db.Set<Package>().AsNoTracking().SingleAsync(p => p.FileId == item.FileId, ct);
        var json = JsonSerializer.Serialize(report.Data ?? []);
        if (package.Units.All(u => u.Id != report.UnitId) || json.Length > MaxState)
            throw new DomainException("training.package_state", "The package sent something that cannot be kept.");
        var state = await db.Set<PackageState>().SingleOrDefaultAsync(s => s.EnrolmentId == enrolmentId && s.ItemId == item.Id && s.UnitId == report.UnitId, ct);
        if (state is null)
            db.Add(state = new PackageState(enrolmentId, item.Id, report.UnitId));
        var data = report.Data ?? [];
        state.Data = json;
        // A part that was finished once stays finished, also when somebody opens it again.
        state.IsDone |= data.GetValueOrDefault("cmi.core.lesson_status") is "passed" or "completed" || data.GetValueOrDefault("cmi.success_status") == "passed"
            || (data.GetValueOrDefault("cmi.completion_status") == "completed" && data.GetValueOrDefault("cmi.success_status") != "failed");
        if (decimal.TryParse(data.GetValueOrDefault("cmi.core.score.raw") ?? data.GetValueOrDefault("cmi.score.raw"), System.Globalization.CultureInfo.InvariantCulture, out var score) && score is >= 0 and <= 10_000)
            state.Score = Math.Max(state.Score ?? 0, Math.Round(score, 2));
    }

    public async Task<bool> IsDoneAsync(Guid enrolmentId, Item item, CancellationToken ct)
    {
        var units = (await db.Set<Package>().AsNoTracking().SingleAsync(p => p.FileId == item.FileId, ct)).Units;
        var done = await db.Set<PackageState>().Where(s => s.EnrolmentId == enrolmentId && s.ItemId == item.Id && s.IsDone).Select(s => s.UnitId).ToListAsync(ct);
        return units.All(u => done.Contains(u.Id));
    }

    /// <summary>One file of a package, for whoever has the proof. Pages get the small program that answers the package.</summary>
    public async Task<IResult> SendAsync(string proof, string path, HttpContext http, CancellationToken ct)
    {
        Ticket ticket;
        try
        {
            ticket = JsonSerializer.Deserialize<Ticket>(Protector.Unprotect(proof))!;
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            throw new NotFoundException("File");
        }
        var wanted = Clean(path) ?? throw new NotFoundException("File");
        var fileId = await db.Set<PackagePart>().Where(p => p.PackageId == ticket.PackageId && p.Path == wanted).Select(p => (Guid?)p.FileId).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("File");
        var file = await files.GetAsync(fileId, ct);
        // Even when somebody opens the address by itself, the page stays shut in: it never counts as a page of this application.
        http.Response.Headers.ContentSecurityPolicy = "sandbox allow-scripts allow-forms allow-popups allow-modals";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        http.Response.Headers["Referrer-Policy"] = "no-referrer";
        // Shut in, the page counts as a stranger to its own files. The proof in the address is what protects them.
        http.Response.Headers.AccessControlAllowOrigin = "*";
        http.Response.Headers.CacheControl = "private, no-store";
        if (file.ContentType != "text/html" || file.Length > 20_000_000)
            return Results.Stream(files.Open(file), file.ContentType, enableRangeProcessing: true);

        var state = ticket.EnrolmentId is { } enrolment
            ? await db.Set<PackageState>().AsNoTracking().Where(s => s.EnrolmentId == enrolment && s.ItemId == ticket.ItemId && s.UnitId == ticket.UnitId).Select(s => s.Data).SingleOrDefaultAsync(ct) : null;
        var bytes = await files.ReadAsync(file, ct);
        var script = $"<script>{Player.Replace("__TICKET__", JsonSerializer.Serialize(proof)).Replace("__UNIT__", JsonSerializer.Serialize(ticket.UnitId))
            .Replace("__LEARNER__", JsonSerializer.Serialize(ticket.Learner)).Replace("__NUMBER__", JsonSerializer.Serialize(ticket.LearnerId)).Replace("__DATA__", Safe(state ?? "{}"))}</script>";
        return Results.Bytes(Insert(bytes, Encoding.ASCII.GetBytes(script)), "text/html");
    }

    /// <summary>JSON whose every letter is plain ASCII and that cannot end the script element.</summary>
    private static string Safe(string json) => JsonSerializer.Serialize(JsonSerializer.Deserialize<Dictionary<string, string>>(json));

    /// <summary>Puts the program where the head begins, without touching the letters of the page, whatever alphabet it is written in.</summary>
    private static byte[] Insert(byte[] page, byte[] script)
    {
        var text = Encoding.Latin1.GetString(page);
        var at = System.Text.RegularExpressions.Regex.Match(text, @"<head(\s[^>]*)?>", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } head ? head.Index + head.Length
            : System.Text.RegularExpressions.Regex.Match(text, @"<html(\s[^>]*)?>", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } html ? html.Index + html.Length : 0;
        return [.. page[..at], .. script, .. page[at..]];
    }

    /// <summary>The interface of SCORM 1.2 (window.API) and 2004 (window.API_1484_11), as far as packages use it in practice.</summary>
    private const string Player = """
        (function(){
        var d=__DATA__,t=__TICKET__,u=__UNIT__,dirty=false,last="0",old=!!d["cmi.core.lesson_status"]||!!d["cmi.completion_status"];
        var fixed={"cmi.core.student_name":__LEARNER__,"cmi.core.student_id":__NUMBER__,"cmi.learner_name":__LEARNER__,"cmi.learner_id":__NUMBER__,
        "cmi.core.credit":"credit","cmi.credit":"credit","cmi.core.lesson_mode":"normal","cmi.mode":"normal","cmi.core.entry":old?"resume":"ab-initio","cmi.entry":old?"resume":"ab-initio",
        "cmi.launch_data":"","cmi._version":"1.0"};
        var first={"cmi.core.lesson_status":"not attempted","cmi.completion_status":"unknown","cmi.success_status":"unknown","cmi.core.lesson_location":"","cmi.location":"","cmi.suspend_data":""};
        function get(k){last="0";k=String(k);if(k in fixed)return fixed[k];if(k in d)return d[k];if(k in first)return first[k];
        var m=/^(.*)\._count$/.exec(k);if(m){var n=0,p=m[1]+".",x;for(x in d)if(x.indexOf(p)===0){var i=parseInt(x.slice(p.length),10);if(i>=n)n=i+1}return String(n)}
        if(/\._children$/.test(k))return "id,type,result,student_response,learner_response,correct_responses,weighting,latency,time,timestamp,score,status,raw,min,max,scaled";return ""}
        function set(k,v){last="0";k=String(k);if(k in fixed){last="403";return "false"}d[k]=String(v);dirty=true;return "true"}
        function commit(){if(dirty){dirty=false;try{window.top.postMessage({scorm:t,unit:u,data:d},"*")}catch(e){}}return "true"}
        function yes(){last="0";return "true"}
        function error(){return last}function text(){return ""}
        window.API={LMSInitialize:yes,LMSFinish:commit,LMSGetValue:get,LMSSetValue:set,LMSCommit:commit,LMSGetLastError:error,LMSGetErrorString:text,LMSGetDiagnostic:text};
        window.API_1484_11={Initialize:yes,Terminate:commit,GetValue:get,SetValue:set,Commit:commit,GetLastError:error,GetErrorString:text,GetDiagnostic:text};
        setInterval(commit,5000);window.addEventListener("pagehide",commit);
        })();
        """;
}
