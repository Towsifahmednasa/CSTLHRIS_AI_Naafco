using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Payroll;

internal static class SettlementEndpoints
{
    public static void MapSettlements(this RouteGroupBuilder settlements)
    {
        settlements.MapGet("/", async (HrmsDbContext db, ICurrentUser user, ILeavers leavers, IWorkforceFigures workforce, IWorkDays days, BusinessCalendar calendar, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll, Roles.HrHead);
            return (await RowsAsync(db, leavers, workforce, days, calendar, ct)).Select(r => new { r.Person.Id, r.Person.EmployeeNo, r.Person.FullName, r.Person.LastDay, r.Reason, r.Due, State = r.Settlement?.State, r.Settlement?.Net, r.Settlement?.PaidOn });
        });

        settlements.MapGet("/export.xlsx", async (HrmsDbContext db, ICurrentUser user, ILeavers leavers, IWorkforceFigures workforce, IWorkDays days, BusinessCalendar calendar, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll, Roles.HrHead);
            var kinds = Enum.GetValues<SettlementKind>();
            return Excel.File("final-settlements", ["Employee no.", "Name", "Department", "First day", "Last day", "Reason", "Years", .. kinds.Select(k => k.ToString()), "Net", "State", "Paid on"],
                (await RowsAsync(db, leavers, workforce, days, calendar, ct)).Where(r => r.Settlement is not null).Select(r => (object?[])[r.Person.EmployeeNo, r.Person.FullName, r.Person.Department, r.Person.HireDate, r.Person.LastDay,
                    r.Reason, r.Settlement!.Sheet.CountedYears, .. kinds.Select(k => (object?)r.Settlement.Sheet.Lines.Where(l => l.Kind == k).Sum(l => l.Amount)), r.Settlement.Net, r.Settlement.State.ToString(), r.Settlement.PaidOn]));
        });

        settlements.MapGet("/rules", async (HrmsDbContext db, ICurrentUser user, IWorkforceFigures workforce, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll, Roles.HrHead);
            return new { Rules = (await db.Set<SettlementSettings>().AsNoTracking().SingleAsync(ct)).Data, Reasons = (await workforce.LeavingReasonsAsync(ct)).Select(r => new { Code = r.Key, Name = r.Value }) };
        });
        settlements.MapPut("/rules", async (SettlementRules body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll);
            var settings = await db.Set<SettlementSettings>().SingleAsync(ct);
            settings.Set(body);
            await db.SaveChangesAsync(ct);
            return settings.Data;
        });

        settlements.MapGet("/{id:guid}", async (Guid id, HrmsDbContext db, SettlementService service, IWorkforceFigures workforce, ICompany company, ICurrentUser user, IEnumerable<IClearance> clearance, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll, Roles.HrHead);
            var saved = await db.Set<Settlement>().AsNoTracking().SingleOrDefaultAsync(s => s.EmploymentId == id, ct);
            var isOpen = await service.IsOpenAsync(saved, ct);
            var points = await OpenAsync(id, clearance, ct);
            // While it is open it shows how things stand now. Afterwards it shows what was approved.
            var (now, leave) = await service.WorkOutAsync(id, saved?.Entry ?? new(), points.Count > 0, ct);
            var sheet = isOpen ? now : saved!.Sheet;
            return new
            {
                Id = id, State = saved?.State, IsOpen = isOpen, saved?.RequestId, saved?.PaidOn, Entry = saved?.Entry ?? new(), Sheet = sheet, Net = sheet.Lines.Sum(l => l.Amount), Points = points,
                Leave = leave.Select(l => new { l.LeaveTypeId, Name = user.Language == "bn" ? l.NameBn ?? l.Name : l.Name, l.Days, l.IsPaidOut }),
                Reason = sheet.ReasonCode is { } code ? (await workforce.LeavingReasonsAsync(ct)).GetValueOrDefault(code, code) : null, Company = (await company.InfoAsync(ct)).Name,
            };
        });

        settlements.MapPut("/{id:guid}", async (Guid id, SettlementEntry body, SettlementService service, IEnumerable<IClearance> clearance, CancellationToken ct) =>
        {
            await service.SaveAsync(id, body, (await OpenAsync(id, clearance, ct)).Count > 0, ct);
            return new { Id = id };
        });
        settlements.MapPost("/{id:guid}/submit", async (Guid id, SettlementService service, IEnumerable<IClearance> clearance, CancellationToken ct) =>
            Results.Accepted(value: new { RequestId = await service.SubmitAsync(id, (await OpenAsync(id, clearance, ct)).Count > 0, ct) }));
        settlements.MapPost("/{id:guid}/pay", async (Guid id, PayBody body, SettlementService service, CancellationToken ct) =>
        {
            await service.PayAsync(id, body.PaidOn, ct);
            return new { Id = id };
        });
    }

    private sealed record Row(Leaver Person, string? Reason, DateOnly Due, Settlement? Settlement);

    /// <summary>Everybody who leaves or left in the last two years.</summary>
    private static async Task<List<Row>> RowsAsync(HrmsDbContext db, ILeavers leavers, IWorkforceFigures workforce, IWorkDays days, BusinessCalendar calendar, CancellationToken ct)
    {
        var since = calendar.Today.AddYears(-2);
        var rules = (await db.Set<SettlementSettings>().AsNoTracking().SingleAsync(ct)).Data;
        var off = await days.DaysOffAsync(since, ct);
        var reasons = await workforce.LeavingReasonsAsync(ct);
        var saved = await db.Set<Settlement>().AsNoTracking().ToDictionaryAsync(s => s.EmploymentId, ct);
        return (await leavers.SinceAsync(since, null, ct)).Select(p => new Row(p, p.ReasonCode is { } code ? reasons.GetValueOrDefault(code, code) : null, DueSettlements.DueOn(p.LastDay, rules.DueInDays, off), saved.GetValueOrDefault(p.Id))).ToList();
    }

    /// <summary>Things and advances that are not settled. The loans are in the sheet itself.</summary>
    private static async Task<List<OpenPoint>> OpenAsync(Guid employmentId, IEnumerable<IClearance> sources, CancellationToken ct)
    {
        var open = new List<OpenPoint>();
        foreach (var source in sources.Where(s => s is not LoanService))
            open.AddRange(await source.OpenAsync(employmentId, ct));
        return open;
    }
}
