using System.Globalization;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Organization;

public enum OrgList { Locations, CostCentres, JobFamilies, Grades, Units, Positions }
public sealed record OrgImportResult(int Rows, bool IsSaved, IReadOnlyList<RowProblem> Problems);

/// <summary>
/// Builds a new customer's organisation from Excel: one file for each list, in the order of <see cref="OrgList"/>. Either every row is
/// saved or none, and every problem is told at once. What exists already is refused and not changed.
/// </summary>
public sealed class OrgImport(HrmsDbContext db, ICurrentUser user, OrganizationService service)
{
    private const int MaxRows = 2000;

    private static (string Name, string Example)[] Columns(OrgList list) => list switch
    {
        OrgList.Grades => [("Code", "G3"), ("Name", "Officer"), ("NameBn", "কর্মকর্তা"), ("Rank", "3")],
        OrgList.Units => [("Code", "SAL"), ("Name", "Sales"), ("NameBn", "বিক্রয়"), ("Kind", nameof(UnitKind.Department)), ("ParentCode", "HO"), ("LocationCode", ""), ("CostCentreCode", "")],
        OrgList.Positions => [("Code", "SAL-OFF"), ("Title", "Sales officer"), ("TitleBn", "বিক্রয় কর্মকর্তা"), ("UnitCode", "SAL"), ("GradeCode", "G3"), ("Headcount", "10"), ("JobFamilyCode", ""), ("ReportsToCode", "")],
        _ => [("Code", "DHK"), ("Name", "Dhaka"), ("NameBn", "ঢাকা")],
    };

    private static string[] Needed(OrgList list) => list switch
    {
        OrgList.Grades => ["Code", "Name", "Rank"],
        OrgList.Units => ["Code", "Name", "Kind"],
        OrgList.Positions => ["Code", "Title", "UnitCode", "GradeCode", "Headcount"],
        _ => ["Code", "Name"],
    };

    public static IResult Template(OrgList list) => Excel.Template(list.ToString(), Columns(list));

    public async Task<OrgImportResult> RunAsync(OrgList list, Stream file, bool save, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin);
        var rows = Excel.Read(file, Needed(list), MaxRows);
        var problems = new List<RowProblem>();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync("organization", ct);
        var known = await CodesAsync(list, ct);
        var seen = new HashSet<string>(known.Keys, StringComparer.OrdinalIgnoreCase);
        var waiting = new List<(int Number, Dictionary<string, string> Cells)>();
        foreach (var row in rows)
        {
            if (Needed(list).FirstOrDefault(c => !row.Cells.ContainsKey(c)) is { } empty)
                problems.Add(new(row.Number, empty, "text.required", $"{empty} is missing."));
            else if (!seen.Add(row.Cells["Code"]))
                problems.Add(new(row.Number, "Code", "duplicate", $"{row.Cells["Code"]} exists already."));
            else
                waiting.Add(row);
        }

        var others = new Dictionary<OrgList, Dictionary<string, Guid>>();
        foreach (var other in list switch { OrgList.Units => new[] { OrgList.Locations, OrgList.CostCentres }, OrgList.Positions => [OrgList.Units, OrgList.Grades, OrgList.JobFamilies], _ => [] })
            others[other] = await CodesAsync(other, ct);

        // What stands above comes first. Whoever is left when nothing can be added any more names something that is missing, or itself.
        var above = list switch { OrgList.Units => "ParentCode", OrgList.Positions => "ReportsToCode", _ => null };
        for (var added = 1; added > 0;)
        {
            var ready = waiting.Where(r => above is null || !r.Cells.TryGetValue(above, out var code) || known.ContainsKey(code)).ToList();
            waiting.RemoveAll(ready.Contains);
            added = ready.Count;
            foreach (var row in ready)
            {
                try
                {
                    known[row.Cells["Code"]] = await AddAsync(list, row.Cells, known, others, ct);
                }
                catch (Exception e) when (e is DomainException or NotFoundException)
                {
                    problems.Add(new(row.Number, null, (e as DomainException)?.Code ?? "not_found", e.Message));
                }
            }
        }
        problems.AddRange(waiting.Select(r => new RowProblem(r.Number, above, "import.above", $"{r.Cells[above!]} was not found.")));
        var isSaved = save && problems.Count == 0 && rows.Count > 0;
        if (isSaved)
            await transaction.CommitAsync(ct);
        return new(rows.Count, isSaved, problems.OrderBy(p => p.Row).Take(200).ToList());
    }

    private async Task<Guid> AddAsync(OrgList list, Dictionary<string, string> cells, Dictionary<string, Guid> known, Dictionary<OrgList, Dictionary<string, Guid>> others, CancellationToken ct)
    {
        var (code, bangla) = (Words.Text(cells["Code"], 50), Words.Optional(cells.GetValueOrDefault(list == OrgList.Positions ? "TitleBn" : "NameBn")));
        Guid? Other(OrgList kind, string column) => !cells.TryGetValue(column, out var text) ? null
            : others[kind].TryGetValue(text, out var id) ? id : throw new DomainException("import.unknown", $"{column}: {text} was not found.");
        Guid? Above(string column) => cells.TryGetValue(column, out var text) ? known[text] : null;
        int Number(string column) => int.TryParse(cells[column], NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : throw new DomainException("import.value", $"{column} must be a number.");

        switch (list)
        {
            case OrgList.Units:
                if (!Enum.TryParse<UnitKind>(cells["Kind"], true, out var kind) || !Enum.IsDefined(kind))
                    throw new DomainException("unit.kind", "Choose the kind of unit.");
                return await service.ImportUnitAsync(code, new(Words.Text(cells["Name"]), bangla, kind, Above("ParentCode"), Other(OrgList.Locations, "LocationCode"), Other(OrgList.CostCentres, "CostCentreCode"), null), ct);
            case OrgList.Positions:
                return await service.ImportPositionAsync(code, new(Words.Text(cells["Title"]), bangla, Other(OrgList.Units, "UnitCode")!.Value, Other(OrgList.Grades, "GradeCode")!.Value, Number("Headcount"), Other(OrgList.JobFamilies, "JobFamilyCode"), Above("ReportsToCode")), ct);
        }
        TenantEntity entry = list == OrgList.Grades ? new Grade(code, Words.Text(cells["Name"]), bangla, Number("Rank")) : new ListItem(KindOf(list), code, Words.Text(cells["Name"]), bangla);
        db.Add(entry);
        await db.SaveChangesAsync(ct);
        return entry.Id;
    }

    private static ListKind KindOf(OrgList list) => list switch { OrgList.Locations => ListKind.Location, OrgList.CostCentres => ListKind.CostCentre, _ => ListKind.JobFamily };

    private async Task<Dictionary<string, Guid>> CodesAsync(OrgList list, CancellationToken ct)
    {
        var codes = list switch
        {
            OrgList.Grades => db.Set<Grade>().Select(g => new { g.Code, g.Id }),
            OrgList.Units => db.Set<Department>().Select(d => new { d.Code, d.Id }),
            OrgList.Positions => db.Set<Position>().Select(p => new { p.Code, p.Id }),
            _ => db.Set<ListItem>().Where(i => i.Kind == KindOf(list)).Select(i => new { i.Code, i.Id }),
        };
        return await codes.ToDictionaryAsync(c => c.Code, c => c.Id, StringComparer.OrdinalIgnoreCase, ct);
    }
}

internal static class OrgImportEndpoints
{
    public static void MapOrgImport(this RouteGroupBuilder org)
    {
        org.MapGet("/import/{list}/template", (OrgList list, ICurrentUser user) =>
        {
            user.RequireRole(Roles.HrAdmin);
            return OrgImport.Template(list);
        });

        org.MapPost("/import/{list}", async (OrgList list, IFormFile file, OrgImport import, CancellationToken ct, [FromQuery] bool save = false) =>
        {
            if (file.Length > Uploads.MaxBytes)
                throw new DomainException("import.file", "Choose an Excel (.xlsx) file made from the template.");
            await using var stream = file.OpenReadStream();
            return await import.RunAsync(list, stream, save, ct);
        }).DisableAntiforgery();
    }
}
