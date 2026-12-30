using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Payroll;

/// <summary>Opening: what somebody had before this program. PaidOut: when they leave. Withdrawal: while they work here.</summary>
public enum FundKind { Opening, Contribution, Interest, Withdrawal, PaidOut, Correction }

/// <summary>One line in somebody's account in the provident fund. What goes out is negative.</summary>
[Confidential(Roles.Payroll, Roles.HrHead)]
public sealed class FundEntry(Guid employmentId, DateOnly on, FundKind kind, decimal own, decimal employer, string? note, Guid? sourceId, string byName) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    public DateOnly On { get; private set; } = on;
    public FundKind Kind { get; private set; } = kind;
    /// <summary>What the employee put in, with its interest.</summary>
    [Sensitive] public decimal Own { get; private set; } = own;
    /// <summary>What the company put in, with its interest.</summary>
    [Sensitive] public decimal Employer { get; private set; } = employer;
    public string? Note { get; private set; } = note;
    /// <summary>The payroll or the interest that it came with.</summary>
    public Guid? SourceId { get; private set; } = sourceId;
    public string ByName { get; private set; } = byName;
}

/// <summary>Interest that was given to everybody for a stretch of months.</summary>
public sealed class FundInterest(DateOnly from, DateOnly until, decimal percent, decimal total, int people, string byName) : TenantEntity
{
    public DateOnly From { get; private set; } = from;
    public DateOnly Until { get; private set; } = until;
    public decimal Percent { get; private set; } = percent;
    public decimal Total { get; private set; } = total;
    public int People { get; private set; } = people;
    public string ByName { get; private set; } = byName;
}

/// <param name="Percent">For a whole year.</param>
/// <param name="Until">The last month that counts.</param>
public sealed record InterestBody(DateOnly From, DateOnly Until, decimal Percent);
public sealed record FundEntryBody(Guid EmploymentId, DateOnly On, FundKind Kind, decimal Own, decimal Employer, string? Note);

public sealed class FundService(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IEmployeeDirectory employees) : IBackgroundWork
{
    /// <summary>Books what the paid payrolls put into the fund. Also those that were paid before the fund was kept here.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        foreach (var run in await db.Set<PayrollRun>().Where(r => r.State == RunState.Paid && !r.IsInFund).OrderBy(r => r.Month).ToListAsync(ct))
        {
            await BookAsync(run, ct);
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task BookAsync(PayrollRun run, CancellationToken ct)
    {
        var uses = await db.Set<PayComponent>().Where(c => c.Use == ComponentUse.Fund || c.Use == ComponentUse.EmployerFund).ToDictionaryAsync(c => c.Id, c => c.Use, ct);
        foreach (var result in await db.Set<PayResult>().AsNoTracking().Where(r => r.RunId == run.Id).ToListAsync(ct))
        {
            decimal Of(ComponentUse use) => result.Lines.Where(l => uses.GetValueOrDefault(l.ComponentId) == use).Sum(l => l.Amount);
            var (own, employer) = (Of(ComponentUse.Fund), Of(ComponentUse.EmployerFund));
            if (own != 0 || employer != 0)
                db.Add(new FundEntry(result.EmploymentId, run.Month.AddMonths(1).AddDays(-1), FundKind.Contribution, own, employer, null, run.Id, "System"));
        }
        run.IsInFund = true;
    }

    public async Task<(decimal Own, decimal Employer)> BalanceAsync(Guid employmentId, CancellationToken ct)
    {
        var sum = await db.Set<FundEntry>().Where(e => e.EmploymentId == employmentId).GroupBy(e => 1).Select(g => new { Own = g.Sum(e => e.Own), Employer = g.Sum(e => e.Employer) }).SingleOrDefaultAsync(ct);
        return (sum?.Own ?? 0, sum?.Employer ?? 0);
    }

    public async Task<Guid> AddAsync(FundEntryBody body, CancellationToken ct)
    {
        user.RequireRole(Roles.Payroll);
        if (body.EmploymentId == user.EmploymentId)
            throw new ForbiddenException("Somebody else has to do this for you.");
        if (body.Kind is FundKind.Contribution or FundKind.Interest || !Enum.IsDefined(body.Kind) || (body.Own == 0 && body.Employer == 0) || body.Own != Money.Round(body.Own) || body.Employer != Money.Round(body.Employer)
            || Math.Abs(body.Own) + Math.Abs(body.Employer) > 1_000_000_000 || (body.Kind != FundKind.Correction && (body.Own < 0 || body.Employer < 0)) || body.On > calendar.Today || body.On.Year < 1970)
            throw new DomainException("fund.entry", "Check the kind, the day and the amounts.");
        if (body.Kind == FundKind.Correction && PayrollModule.Optional(body.Note) is null)
            throw new DomainException("fund.why", "Say why the account is corrected.");
        await employees.GetLastKnownAsync(body.EmploymentId, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync("fund", ct);
        await RequireAfterInterestAsync(body.On, ct);
        if (body.Kind == FundKind.Opening && await db.Set<FundEntry>().AnyAsync(e => e.EmploymentId == body.EmploymentId && e.Kind == FundKind.Opening, ct))
            throw new ConflictException("This account has an opening balance already.");
        var sign = body.Kind is FundKind.Withdrawal or FundKind.PaidOut ? -1 : 1;
        var (own, employer) = await BalanceAsync(body.EmploymentId, ct);
        if (own + sign * body.Own < 0 || employer + sign * body.Employer < 0)
            throw new DomainException("fund.too_much", "There is not so much in the account.");
        var entry = new FundEntry(body.EmploymentId, body.On, body.Kind, sign * body.Own, sign * body.Employer, PayrollModule.Optional(body.Note), null, user.DisplayName);
        db.Add(entry);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return entry.Id;
    }

    public async Task RemoveAsync(Guid id, CancellationToken ct)
    {
        user.RequireRole(Roles.Payroll);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync("fund", ct);
        var entry = await db.Set<FundEntry>().SingleOrDefaultAsync(e => e.Id == id && e.SourceId == null, ct) ?? throw new NotFoundException("Entry");
        if (entry.EmploymentId == user.EmploymentId)
            throw new ForbiddenException("Somebody else has to do this for you.");
        await RequireAfterInterestAsync(entry.On, ct);
        var (own, employer) = await BalanceAsync(entry.EmploymentId, ct);
        if (own - entry.Own < 0 || employer - entry.Employer < 0)
            throw new DomainException("fund.too_much", "There is not so much in the account.");
        db.Remove(entry);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public sealed record InterestRow(Guid EmploymentId, decimal Before, decimal Own, decimal Employer);

    /// <summary>Each month earns a twelfth of the yearly rate on what lay in the account when it began.</summary>
    public static IReadOnlyList<InterestRow> Interest(IEnumerable<FundEntry> entries, InterestBody body)
    {
        var rows = new List<InterestRow>();
        foreach (var account in entries.GroupBy(e => e.EmploymentId))
        {
            var (own, employer, before) = (0m, 0m, 0m);
            for (var month = body.From; month <= body.Until; month = month.AddMonths(1))
            {
                var there = account.Where(e => e.On < month).ToList();
                before = there.Sum(e => e.Own + e.Employer);
                own += Math.Max(0, there.Sum(e => e.Own)) * body.Percent / 1200;
                employer += Math.Max(0, there.Sum(e => e.Employer)) * body.Percent / 1200;
            }
            var (a, b) = (Money.Round(own), Money.Round(employer));
            if (a + b > 0)
                rows.Add(new(account.Key, before, a, b));
        }
        return rows;
    }

    public async Task<IReadOnlyList<InterestRow>> PreviewAsync(InterestBody body, CancellationToken ct)
    {
        user.RequireRole(Roles.Payroll);
        if (body.From.Day != 1 || body.Until.Day != 1 || body.Until < body.From || body.Until > body.From.AddMonths(11) || body.Percent is <= 0 or > 50 || body.Until.AddMonths(1) > calendar.Today)
            throw new DomainException("fund.interest", "Choose up to twelve months that are over, and a rate of up to 50 percent a year.");
        if (await db.Set<FundInterest>().AnyAsync(i => i.Until >= body.From, ct))
            throw new DomainException("fund.interest_twice", "Interest was given for these months already, or for later ones.");
        // What was paid into the fund for these months must be in it first.
        if (await db.Set<PayrollRun>().AnyAsync(r => r.Month <= body.Until && r.State != RunState.Paid && r.State != RunState.Reversed, ct))
            throw new DomainException("fund.unpaid", "Finish the payrolls of these months first.");
        return Interest(await db.Set<FundEntry>().AsNoTracking().ToListAsync(ct), body);
    }

    public async Task<Guid> GiveInterestAsync(InterestBody body, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync("fund", ct);
        await RunAsync(ct);
        var rows = await PreviewAsync(body, ct);
        if (rows.Count == 0)
            throw new DomainException("fund.empty", "Nothing lay in the fund in these months.");
        var given = new FundInterest(body.From, body.Until, body.Percent, rows.Sum(r => r.Own + r.Employer), rows.Count, user.DisplayName);
        db.Add(given);
        var on = body.Until.AddMonths(1).AddDays(-1);
        db.AddRange(rows.Select(r => new FundEntry(r.EmploymentId, on, FundKind.Interest, r.Own, r.Employer, null, given.Id, user.DisplayName)));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return given.Id;
    }

    public async Task TakeBackInterestAsync(Guid id, CancellationToken ct)
    {
        user.RequireRole(Roles.Payroll);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync("fund", ct);
        var last = await db.Set<FundInterest>().OrderByDescending(i => i.Until).FirstOrDefaultAsync(ct);
        if (last?.Id != id)
            throw new ConflictException("Only the latest interest can be taken back.");
        var entries = await db.Set<FundEntry>().Where(e => e.SourceId == id).ToListAsync(ct);
        var ids = entries.Select(e => e.EmploymentId).ToList();
        var balances = await db.Set<FundEntry>().Where(e => ids.Contains(e.EmploymentId)).GroupBy(e => e.EmploymentId).Select(g => new { g.Key, Own = g.Sum(e => e.Own), Employer = g.Sum(e => e.Employer) }).ToDictionaryAsync(g => g.Key, ct);
        if (entries.Any(e => balances[e.EmploymentId].Own < e.Own || balances[e.EmploymentId].Employer < e.Employer))
            throw new ConflictException("Somebody was paid out of this interest already. Correct the accounts one by one.");
        db.RemoveRange(entries);
        db.Remove(last);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task RequireAfterInterestAsync(DateOnly on, CancellationToken ct)
    {
        if (await db.Set<FundInterest>().MaxAsync(i => (DateOnly?)i.Until, ct) is { } until && on < until.AddMonths(1))
            throw new DomainException("fund.closed", "Interest was given up to this day already. Use a later day.");
    }

    public sealed record AccountRow(Guid Id, string EmployeeNo, string Name, string Department, bool HasLeft, decimal Own, decimal Employer);

    public async Task<List<AccountRow>> AccountsAsync(CancellationToken ct)
    {
        user.RequireRole(Roles.Payroll, Roles.HrHead);
        var sums = await db.Set<FundEntry>().GroupBy(e => e.EmploymentId).Select(g => new { g.Key, Own = g.Sum(e => e.Own), Employer = g.Sum(e => e.Employer) }).ToListAsync(ct);
        var here = (await employees.EveryoneAsync(ct)).ToDictionary(p => p.Id);
        var names = await employees.NamesAsync(sums.Select(s => s.Key).Where(id => !here.ContainsKey(id)).ToList(), ct);
        return sums.Select(s => here.TryGetValue(s.Key, out var p) ? new AccountRow(p.Id, p.EmployeeNo, p.FullName, p.Department, false, s.Own, s.Employer)
            : new(s.Key, "", names.GetValueOrDefault(s.Key) ?? "?", "", true, s.Own, s.Employer)).OrderBy(r => r.HasLeft).ThenBy(r => r.EmployeeNo).ThenBy(r => r.Name).ToList();
    }
}

internal static class FundEndpoints
{
    public static void MapFund(this RouteGroupBuilder fund)
    {
        fund.MapGet("/", async (FundService service, HrmsDbContext db, CancellationToken ct) => new
        {
            Accounts = await service.AccountsAsync(ct),
            Interests = await db.Set<FundInterest>().AsNoTracking().OrderByDescending(i => i.Until).Select(i => new { i.Id, i.From, i.Until, i.Percent, i.Total, i.People, i.ByName }).ToListAsync(ct),
        });

        // The statement: for the person and for payroll.
        fund.MapGet("/{id:guid}", async (Guid id, HrmsDbContext db, IEmployeeDirectory employees, ICurrentUser user, CancellationToken ct) =>
        {
            if (id != user.EmploymentId && !user.SeesSalaries())
                throw new NotFoundException("Account");
            var person = await employees.GetLastKnownAsync(id, ct);
            var (own, employer) = (0m, 0m);
            var rows = (await db.Set<FundEntry>().AsNoTracking().Where(e => e.EmploymentId == id).ToListAsync(ct)).OrderBy(e => e.On).ThenBy(e => e.Kind == FundKind.Interest).ThenBy(e => e.Id).Select(e =>
            {
                (own, employer) = (own + e.Own, employer + e.Employer);
                return new { e.Id, e.On, e.Kind, e.Own, e.Employer, Balance = own + employer, e.Note, e.ByName, CanRemove = e.SourceId is null && user.IsInRole(Roles.Payroll) && id != user.EmploymentId };
            }).ToList();
            var fundNo = (await db.Set<PayProfile>().AsNoTracking().SingleOrDefaultAsync(p => p.EmploymentId == id, ct))?.Data;
            return new { person.Id, person.FullName, person.EmployeeNo, person.Department, fundNo?.FundNo, IsMember = fundNo?.InFund == true, Own = own, Employer = employer, Entries = rows };
        });

        fund.MapPost("/entries", async (FundEntryBody body, FundService service, CancellationToken ct) => Results.Json(new { Id = await service.AddAsync(body, ct) }, statusCode: StatusCodes.Status201Created));
        fund.MapDelete("/entries/{id:guid}", async (Guid id, FundService service, CancellationToken ct) =>
        {
            await service.RemoveAsync(id, ct);
            return new { Id = id };
        });
        fund.MapPost("/interest/check", async (InterestBody body, FundService service, CancellationToken ct) =>
        {
            var rows = await service.PreviewAsync(body, ct);
            return new { People = rows.Count, Total = rows.Sum(r => r.Own + r.Employer) };
        }).WithMetadata(OnlyAsks.Mark);
        fund.MapPost("/interest", async (InterestBody body, FundService service, CancellationToken ct) => Results.Json(new { Id = await service.GiveInterestAsync(body, ct) }, statusCode: StatusCodes.Status201Created));
        fund.MapDelete("/interest/{id:guid}", async (Guid id, FundService service, CancellationToken ct) =>
        {
            await service.TakeBackInterestAsync(id, ct);
            return new { Id = id };
        });
        fund.MapGet("/balances.xlsx", async (FundService service, BusinessCalendar calendar, CancellationToken ct) =>
            Excel.File($"fund-{calendar.Today:yyyy-MM-dd}", ["Employee no.", "Name", "Department", "Has left", "Employee's part", "Company's part", "Together"],
                (await service.AccountsAsync(ct)).Select(r => new object?[] { r.EmployeeNo, r.Name, r.Department, r.HasLeft ? "yes" : "no", r.Own, r.Employer, r.Own + r.Employer })));
    }
}
