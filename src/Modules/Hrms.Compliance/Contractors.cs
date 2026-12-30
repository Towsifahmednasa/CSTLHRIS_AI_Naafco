using System.Globalization;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Compliance;

/// <summary>A firm whose people work on the site of the company, such as guards and cleaners.</summary>
/// <param name="LicenceNo">The licence of a contracting agency.</param>
/// <param name="OwnerId">Who in the company looks after them.</param>
public sealed record ContractorData(
    string Name, string? Work = null, string? Contact = null, string? Phone = null, string? Email = null, string? Address = null, string? TaxNo = null,
    string? LicenceNo = null, DateOnly? LicenceUntil = null, DateOnly? InsuredUntil = null, DateOnly? From = null, DateOnly? Until = null, Guid? OwnerId = null, bool IsRetired = false)
{
    public ContractorData Checked() => Until < From ? throw new DomainException("comp.dates", "The last day cannot be before the first.") : this with
    {
        Name = Words.Text(Name), Work = Words.Optional(Work), Contact = Words.Optional(Contact), Phone = Words.Optional(Phone, 50), Email = Words.Optional(Email), Address = Words.Optional(Address, 500), TaxNo = Words.Optional(TaxNo, 50), LicenceNo = Words.Optional(LicenceNo, 100),
    };
}

public sealed class Contractor(ContractorData data) : TenantEntity
{
    private Contractor() : this(null!) { }

    public ContractorData Data { get; internal set; } = data;
}

/// <param name="IdNo">The number of the national identity card or passport.</param>
/// <param name="FitUntil">Until when the health check counts.</param>
/// <param name="TrainedOn">When they were told the rules of safety on this site.</param>
/// <param name="CheckedOn">When the police or the firm confirmed who they are.</param>
public sealed record ContractorWorkerData(string Name, string? IdNo = null, string? Phone = null, string? Job = null, string? Place = null, DateOnly? From = null, DateOnly? Until = null, DateOnly? FitUntil = null, DateOnly? TrainedOn = null, DateOnly? CheckedOn = null)
{
    public ContractorWorkerData Checked() => Until < From ? throw new DomainException("comp.dates", "The last day cannot be before the first.") : this with
    {
        Name = Words.Text(Name), IdNo = Words.Optional(IdNo, 50), Phone = Words.Optional(Phone, 50), Job = Words.Optional(Job), Place = Words.Optional(Place),
    };

    /// <summary>What is missing or has ended while they still work here.</summary>
    public IEnumerable<string> Gaps(DateOnly today)
    {
        if (Until < today)
            yield break;
        if (IdNo is null) yield return "Id";
        if (FitUntil is null || FitUntil < today) yield return "Fit";
        if (TrainedOn is null) yield return "Trained";
        if (CheckedOn is null) yield return "Checked";
    }
}

public sealed class ContractorWorker(Guid contractorId, ContractorWorkerData data) : TenantEntity
{
    private ContractorWorker() : this(default, null!) { }

    public Guid ContractorId { get; private set; } = contractorId;
    [Sensitive] public ContractorWorkerData Data { get; internal set; } = data;
}

public sealed record PeopleImportResult(int Rows, bool IsSaved, IReadOnlyList<RowProblem> Problems);

public sealed class ContractorService(HrmsDbContext db, DutyService duties, BusinessCalendar calendar, IEmployeeDirectory employees)
{
    private const int MostRows = 2000;
    public static readonly (string Name, string Example)[] Columns =
        [("Name", "Rahim Uddin"), ("IdNumber", "1990123456789"), ("Phone", "01700000000"), ("Job", "Guard"), ("Place", "Main gate"), ("From", "2026-01-31"), ("Until", ""), ("HealthCheckUntil", "2027-01-31"), ("SafetyTrainingOn", "2026-02-02"), ("BackgroundCheckOn", "2026-01-20")];

    public async Task<Contractor> OpenAsync(Guid id, CancellationToken ct)
    {
        duties.RequireOfficer();
        return await db.Set<Contractor>().SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException("Contractor");
    }

    public async Task<Guid> SaveAsync(Guid? id, ContractorData body, CancellationToken ct)
    {
        duties.RequireOfficer();
        var data = body.Checked();
        if (data.OwnerId is { } owner && (await employees.EveryoneAsync(ct)).All(p => p.Id != owner))
            throw new DomainException("action.owner", "Choose somebody who works here today.");
        var contractor = id is { } known ? await OpenAsync(known, ct) : db.Add(new Contractor(data)).Entity;
        contractor.Data = data;
        await db.SaveChangesAsync(ct);
        return contractor.Id;
    }

    public async Task<ContractorWorker> OpenWorkerAsync(Guid contractorId, Guid id, CancellationToken ct)
    {
        duties.RequireOfficer();
        return await db.Set<ContractorWorker>().SingleOrDefaultAsync(w => w.Id == id && w.ContractorId == contractorId, ct) ?? throw new NotFoundException("Person");
    }

    public async Task<Guid> SaveWorkerAsync(Guid contractorId, Guid? id, ContractorWorkerData body, CancellationToken ct)
    {
        await OpenAsync(contractorId, ct);
        var data = body.Checked();
        var worker = id is { } known ? await OpenWorkerAsync(contractorId, known, ct) : db.Add(new ContractorWorker(contractorId, data)).Entity;
        worker.Data = data;
        await db.SaveChangesAsync(ct);
        return worker.Id;
    }

    public async Task RemoveWorkerAsync(Guid contractorId, Guid id, CancellationToken ct)
    {
        db.Remove(await OpenWorkerAsync(contractorId, id, ct));
        await db.SaveChangesAsync(ct);
        await db.Set<ComplianceFile>().Where(f => f.Owner == FileOwner.ContractorWorker && f.OwnerId == id).ExecuteDeleteAsync(ct);
    }

    /// <summary>All rows or none. Somebody who is on the list already, by the number of the identity card, gets the new values.</summary>
    public async Task<PeopleImportResult> ImportAsync(Guid contractorId, Stream file, bool save, CancellationToken ct)
    {
        await OpenAsync(contractorId, ct);
        var rows = Excel.Read(file, ["Name"], MostRows);
        var problems = new List<RowProblem>();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"contractor:{contractorId}", ct);
        var known = (await db.Set<ContractorWorker>().Where(w => w.ContractorId == contractorId).ToListAsync(ct)).Where(w => w.Data.IdNo is not null).GroupBy(w => w.Data.IdNo!).ToDictionary(g => g.Key, g => g.First());
        var (inFile, added, changed) = (new HashSet<string>(), new List<ContractorWorker>(), 0);
        foreach (var (number, cells) in rows)
        {
            var before = problems.Count;
            string? Cell(string column, int most = 200)
            {
                var text = cells.GetValueOrDefault(column)?.Trim();
                if (text?.Length > most)
                    problems.Add(new(number, column, "import.value", "This is too long."));
                return string.IsNullOrEmpty(text) ? null : text;
            }
            DateOnly? Day(string column)
            {
                if (Cell(column) is not { } text)
                    return null;
                if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                    return day;
                problems.Add(new(number, column, "import.value", "Write the day as 2026-01-31."));
                return null;
            }
            var data = new ContractorWorkerData(Cell("Name") ?? "", Cell("IdNumber", 50), Cell("Phone", 50), Cell("Job"), Cell("Place"), Day("From"), Day("Until"), Day("HealthCheckUntil"), Day("SafetyTrainingOn"), Day("BackgroundCheckOn"));
            if (data.Name == "")
                problems.Add(new(number, "Name", "import.value", "Fill this in, with up to 200 characters."));
            if (data.Until < data.From)
                problems.Add(new(number, "Until", "comp.dates", "The last day cannot be before the first."));
            if (data.IdNo is { } no && !inFile.Add(no))
                problems.Add(new(number, "IdNumber", "duplicate", $"{no} is in this file twice."));
            if (problems.Count > before)
                continue;
            if (data.IdNo is { } mine && known.TryGetValue(mine, out var worker))
                (worker.Data, changed) = (data, changed + 1);
            else
                added.Add(new(contractorId, data));
        }
        var isSaved = save && problems.Count == 0 && added.Count + changed > 0;
        if (isSaved)
        {
            db.AddRange(added);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        db.ChangeTracker.Clear();
        return new(added.Count + changed, isSaved, problems.OrderBy(p => p.Row).Take(200).ToList());
    }

    /// <summary>Firms in use with their people, and how many of those have a gap in their papers.</summary>
    public async Task<List<(Contractor Firm, List<ContractorWorker> People)>> AllAsync(CancellationToken ct)
    {
        var people = (await db.Set<ContractorWorker>().AsNoTracking().ToListAsync(ct)).ToLookup(w => w.ContractorId);
        return (await db.Set<Contractor>().AsNoTracking().ToListAsync(ct)).OrderBy(c => c.Data.IsRetired).ThenBy(c => c.Data.Name).Select(c => (c, people[c.Id].OrderBy(w => w.Data.Until < calendar.Today).ThenBy(w => w.Data.Name).ToList())).ToList();
    }
}

/// <summary>Papers of firms that end, and people of theirs who work here without papers that count.</summary>
internal sealed class ContractorPapers(ContractorService contractors, DutyService duties, ICurrentUser user, BusinessCalendar calendar, IEmployeeDirectory employees) : IOpenMatters
{
    public async Task<IReadOnlyList<Matter>> MattersAsync(DateOnly until, CancellationToken ct)
    {
        if (!duties.IsOfficer)
            return [];
        var (today, matters) = (calendar.Today, new List<Matter>());
        var firms = (await contractors.AllAsync(ct)).Where(f => !f.Firm.Data.IsRetired && !(f.Firm.Data.Until < today)).ToList();
        var names = await employees.NamesAsync(firms.Select(f => f.Firm.Data.OwnerId).OfType<Guid>().Distinct().ToList(), ct);
        foreach (var (firm, people) in firms)
        {
            var (d, link) = (firm.Data, $"/compliance/contractors/{firm.Id}");
            var owner = d.OwnerId is { } id && id != user.EmploymentId ? names.GetValueOrDefault(id) : null;
            foreach (var (kind, day) in new[] { ("ContractorLicence", d.LicenceUntil), ("ContractorInsurance", d.InsuredUntil), ("ContractorEnds", d.Until) })
            {
                if (day <= until)
                    matters.Add(new(kind, d.Name, null, owner, day.Value, link));
            }
            var fit = people.Where(w => !(w.Data.Until < today) && w.Data.FitUntil <= until).ToList();
            if (fit.Count > 0)
                matters.Add(new("ContractorHealth", d.Name, null, owner, fit.Min(w => w.Data.FitUntil!.Value), link, fit.Count));
        }
        return matters;
    }
}

internal static class ContractorEndpoints
{
    private static IResult Created(Guid id) => Results.Json(new { Id = id }, statusCode: StatusCodes.Status201Created);

    public static void MapContractors(this RouteGroupBuilder compliance)
    {
        var firms = compliance.MapGroup("/contractors");
        firms.MapGet("/", async (ContractorService service, DutyService duties, BusinessCalendar calendar, CancellationToken ct) =>
        {
            duties.RequireOfficer();
            var today = calendar.Today;
            return (await service.AllAsync(ct)).Select(f => new { f.Firm.Id, f.Firm.Data, People = f.People.Count(w => !(w.Data.Until < today)), WithGaps = f.People.Count(w => w.Data.Gaps(today).Any()) });
        });
        firms.MapPost("/", async (ContractorData body, ContractorService service, CancellationToken ct) => Created(await service.SaveAsync(null, body, ct)));
        firms.MapGet("/people.xlsx", async (ContractorService service, DutyService duties, BusinessCalendar calendar, CancellationToken ct) =>
        {
            duties.RequireOfficer();
            return Excel.File("contractor-people", ["Firm", "Name", "Id number", "Phone", "Job", "Place", "From", "Until", "Health check until", "Safety training on", "Background check on", "Missing"],
                (await service.AllAsync(ct)).SelectMany(f => f.People.Select(w => new object?[] { f.Firm.Data.Name, w.Data.Name, w.Data.IdNo, w.Data.Phone, w.Data.Job, w.Data.Place, w.Data.From, w.Data.Until, w.Data.FitUntil, w.Data.TrainedOn, w.Data.CheckedOn, string.Join(", ", w.Data.Gaps(calendar.Today)) })));
        });
        firms.MapGet("/{id:guid}", async (Guid id, HrmsDbContext db, ContractorService service, IEmployeeDirectory employees, BusinessCalendar calendar, CancellationToken ct) =>
        {
            var firm = await service.OpenAsync(id, ct);
            var people = (await db.Set<ContractorWorker>().AsNoTracking().Where(w => w.ContractorId == id).ToListAsync(ct)).OrderBy(w => w.Data.Until < calendar.Today).ThenBy(w => w.Data.Name).ToList();
            var ids = people.Select(w => w.Id).ToList();
            var files = (await db.Set<ComplianceFile>().Where(f => f.Owner == FileOwner.ContractorWorker && ids.Contains(f.OwnerId)).Select(f => new { f.OwnerId, f.Id, f.Name, f.AddedBy, f.IsShared }).ToListAsync(ct)).ToLookup(f => f.OwnerId);
            return new
            {
                firm.Id, firm.Data, Owner = firm.Data.OwnerId is { } owner ? (await employees.NamesAsync([owner], ct)).GetValueOrDefault(owner) : null, Files = await Endpoints.FilesAsync(FileOwner.Contractor, id, false, db, ct),
                People = people.Select(w => new { w.Id, w.Data, IsGone = w.Data.Until < calendar.Today, Gaps = w.Data.Gaps(calendar.Today), Files = files[w.Id].Select(f => new { f.Id, f.Name, f.AddedBy, f.IsShared }) }),
            };
        });
        firms.MapPut("/{id:guid}", async (Guid id, ContractorData body, ContractorService service, CancellationToken ct) => new { Id = await service.SaveAsync(id, body, ct) });
        firms.MapPost("/{id:guid}/people", async (Guid id, ContractorWorkerData body, ContractorService service, CancellationToken ct) => Created(await service.SaveWorkerAsync(id, null, body, ct)));
        firms.MapPut("/{id:guid}/people/{workerId:guid}", async (Guid id, Guid workerId, ContractorWorkerData body, ContractorService service, CancellationToken ct) => new { Id = await service.SaveWorkerAsync(id, workerId, body, ct) });
        firms.MapDelete("/{id:guid}/people/{workerId:guid}", async (Guid id, Guid workerId, ContractorService service, CancellationToken ct) =>
        {
            await service.RemoveWorkerAsync(id, workerId, ct);
            return Results.NoContent();
        });
        firms.MapGet("/{id:guid}/people/template.xlsx", (Guid id, DutyService duties) =>
        {
            duties.RequireOfficer();
            return Excel.Template("People", ContractorService.Columns);
        });
        firms.MapPost("/{id:guid}/people/import", async (Guid id, IFormFile file, bool save, ContractorService service, CancellationToken ct) =>
        {
            if (file.Length is 0 or > 5 * 1024 * 1024 || !file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
                throw new DomainException("import.file", "Choose an Excel (.xlsx) file made from the template.");
            await using var stream = file.OpenReadStream();
            return await service.ImportAsync(id, stream, save, ct);
        }).DisableAntiforgery(); // signed in by a header, which no other site can send
        MapFiles(firms, "/{id:guid}/files", FileOwner.Contractor, async (service, id, _, ct) => { await service.OpenAsync(id, ct); return id; });
        MapFiles(firms, "/{id:guid}/people/{workerId:guid}/files", FileOwner.ContractorWorker, async (service, id, workerId, ct) => (await service.OpenWorkerAsync(id, workerId ?? default, ct)).Id);
    }

    private static void MapFiles(RouteGroupBuilder firms, string path, FileOwner owner, Func<ContractorService, Guid, Guid?, CancellationToken, Task<Guid>> open)
    {
        firms.MapPost(path, async (Guid id, IFormFile file, ContractorService service, HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, HttpContext http, CancellationToken ct) =>
            await Endpoints.AddFileAsync(owner, await open(service, id, Worker(http), ct), file, false, db, user, calendar, ct)).DisableAntiforgery(); // signed in by a header, which no other site can send
        firms.MapGet(path + "/{fileId:guid}", async (Guid id, Guid fileId, ContractorService service, HrmsDbContext db, HttpContext http, CancellationToken ct) =>
            await Endpoints.SendAsync(owner, await open(service, id, Worker(http), ct), fileId, false, db, http, ct));
        firms.MapDelete(path + "/{fileId:guid}", async (Guid id, Guid fileId, ContractorService service, HrmsDbContext db, HttpContext http, CancellationToken ct) =>
        {
            var of = await open(service, id, Worker(http), ct);
            db.Remove(await db.Set<ComplianceFile>().SingleOrDefaultAsync(f => f.Id == fileId && f.Owner == owner && f.OwnerId == of, ct) ?? throw new NotFoundException("File"));
            await db.SaveChangesAsync(ct);
            return new { Id = fileId };
        });
    }

    private static Guid? Worker(HttpContext http) => Guid.TryParse(http.Request.RouteValues["workerId"]?.ToString(), out var id) ? id : null;
}
