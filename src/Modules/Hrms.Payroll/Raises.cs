using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Payroll;

/// <summary>What a rating is usually worth, in percent. Rating zero stands for people without one.</summary>
public sealed record RaiseGuide(int Rating, decimal Least, decimal Most);

public sealed record RaiseRoundBody(string? Name, DateOnly From, DateOnly Due, decimal BudgetPercent, int RoundTo, int MinServiceMonths, List<RaiseGuide>? Guide);

/// <summary>Proposing: managers enter percentages. Checking: only payroll does. Sent: the salaries wait for approval.</summary>
public enum RaiseState { Proposing, Checking, Sent }

/// <summary>One yearly raise: how much there is, what is usual, and from when it counts.</summary>
public sealed class RaiseRound : TenantEntity
{
    public string Name { get; private set; } = "";
    public DateOnly From { get; private set; }
    /// <summary>Until when the managers propose.</summary>
    public DateOnly Due { get; private set; }
    /// <summary>How much all salaries together may grow.</summary>
    public decimal BudgetPercent { get; private set; }
    /// <summary>New salaries are rounded to a multiple of this.</summary>
    public int RoundTo { get; private set; } = 1;
    public int MinServiceMonths { get; private set; }
    public List<RaiseGuide> Guide { get; private set; } = [];
    public RaiseState State { get; internal set; }
    public Guid? RequestId { get; internal set; }

    public void Set(RaiseRoundBody b)
    {
        if (b.From.Day != 1 || b.BudgetPercent is < 0 or > 100 || b.RoundTo is < 1 or > 1000 || b.MinServiceMonths is < 0 or > 60 || b.Due.DayNumber - b.From.DayNumber > 200
            || (b.Guide ?? []).Any(g => g.Least < 0 || g.Most > 100 || g.Least > g.Most) || (b.Guide ?? []).DistinctBy(g => g.Rating).Count() != (b.Guide ?? []).Count)
            throw new DomainException("raise.rules", "The raise begins on the first day of a month, and all percentages lie between 0 and 100.");
        (Name, From, Due, BudgetPercent, RoundTo, MinServiceMonths, Guide) = (PayrollModule.Text(b.Name), b.From, b.Due, b.BudgetPercent, b.RoundTo, b.MinServiceMonths, b.Guide ?? []);
    }
}

public sealed class RaiseWish(Guid roundId, Guid employmentId) : TenantEntity
{
    public Guid RoundId { get; private set; } = roundId;
    public Guid EmploymentId { get; private set; } = employmentId;
    [Sensitive] public decimal Percent { get; internal set; }
    [Sensitive] public string? Note { get; internal set; }
    public string ByName { get; internal set; } = "";
}

public sealed record RaiseWishBody(Guid EmploymentId, decimal? Percent, string? Note);

public sealed class RaiseService(HrmsDbContext db, ICurrentUser user, IEmployeeDirectory employees, IRatings ratings, SalaryService salaries, IWorkflowService workflow, INotifications notifications)
{
    private const string Page = "/raises";

    /// <param name="Gross">What they earn now. Only for those who see salaries.</param>
    public sealed record Row(
        Guid EmploymentId, string EmployeeNo, string Name, string Position, string Department, string Grade, int? Rating, string? RatingName, decimal? Least, decimal? Most, decimal? Percent, string? Note, string? ByName,
        bool IsTooNew, bool IsMe, decimal? Gross, decimal? NewGross, decimal? Lowest, decimal? Highest, bool HasSalary);

    public async Task<RaiseRound> RoundAsync(Guid id, CancellationToken ct) => await db.Set<RaiseRound>().SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException("Round");

    /// <summary>Everybody for payroll; the own team, without amounts, for a manager.</summary>
    public async Task<List<Row>> RowsAsync(RaiseRound round, CancellationToken ct)
    {
        var sees = user.SeesSalaries();
        var people = (await employees.EveryoneAsync(ct)).Where(p => sees || (p.ManagerId is { } m && m == user.EmploymentId)).Where(p => p.LastDay is null || p.LastDay >= round.From).ToList();
        if (!sees && people.Count == 0)
            throw new NotFoundException("Round");
        var ids = people.Select(p => p.Id).ToList();
        var wishes = await db.Set<RaiseWish>().AsNoTracking().Where(w => w.RoundId == round.Id).ToDictionaryAsync(w => w.EmploymentId, ct);
        var (latest, pay, bands) = (await ratings.LatestAsync(ct), await salaries.LatestAsync(ids, ct), await db.Set<PayBand>().AsNoTracking().ToDictionaryAsync(b => b.GradeId, ct));
        return people.OrderBy(p => p.Department).ThenBy(p => p.EmployeeNo).Select(p =>
        {
            var isMe = p.Id == user.EmploymentId;
            var (wish, band, gross) = (wishes.GetValueOrDefault(p.Id), bands.GetValueOrDefault(p.GradeId), pay.GetValueOrDefault(p.Id)?.Gross);
            int? rating = latest is not null && latest.Of.TryGetValue(p.Id, out var r) ? r : null;
            var guide = round.Guide.FirstOrDefault(g => g.Rating == (rating ?? 0));
            return new Row(p.Id, p.EmployeeNo, p.FullName, p.Position, p.Department, p.Grade, rating, latest?.Scale.FirstOrDefault(s => s.Value == rating)?.Name, guide?.Least, guide?.Most, isMe ? null : wish?.Percent, isMe ? null : wish?.Note,
                isMe ? null : wish?.ByName, p.HireDate.AddMonths(round.MinServiceMonths) > round.From, isMe, sees ? gross : null, sees && !isMe && gross is { } g2 && wish?.Percent is { } percent ? After(g2, percent, round.RoundTo) : null,
                sees ? band?.Lowest : null, sees ? band?.Highest : null, gross is not null);
        }).ToList();
    }

    /// <summary>Rounded to the nearest step, but nobody loses by it.</summary>
    public static decimal After(decimal gross, decimal percent, int step) => Math.Max(gross, Math.Round(gross * (1 + percent / 100) / step, MidpointRounding.AwayFromZero) * step);

    public async Task SaveAsync(Guid id, IReadOnlyList<RaiseWishBody> body, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync("raises", ct);
        var round = await RoundAsync(id, ct);
        var isPayroll = user.IsInRole(Roles.Payroll);
        if (round.State == RaiseState.Sent && !await CameBackAsync(round, ct) || (round.State != RaiseState.Proposing && !isPayroll))
            throw new ConflictException("The proposals for this raise are closed.");
        var rows = (await RowsAsync(round, ct)).ToDictionary(r => r.EmploymentId);
        var old = await db.Set<RaiseWish>().Where(w => w.RoundId == id).ToDictionaryAsync(w => w.EmploymentId, ct);
        var team = user.EmploymentId is { } me ? await employees.TeamAsync(me, ct) : [];
        foreach (var wish in body)
        {
            if (!rows.TryGetValue(wish.EmploymentId, out var row) || (!isPayroll && !team.Contains(wish.EmploymentId)))
                throw new NotFoundException("Employee");
            if (row.IsMe)
                throw new ForbiddenException("Somebody else has to do this for you.");
            var saved = old.GetValueOrDefault(wish.EmploymentId);
            if (wish.Percent is not { } percent)
            {
                if (saved is not null)
                    db.Remove(saved);
                continue;
            }
            var note = PayrollModule.Optional(wish.Note);
            if (percent is < 0 or > 100 || percent != Math.Round(percent, 2))
                throw new DomainException("raise.percent", "Enter a percentage between 0 and 100.");
            if (row.IsTooNew && percent > 0)
                throw new DomainException("raise.too_new", $"{row.Name} has not been here long enough for this raise.");
            if (note is null && (percent > row.Most || percent < row.Least))
                throw new DomainException("raise.reason", $"{row.Name}: say why the raise lies outside of what is usual for this rating.");
            if (saved is null)
                db.Add(saved = new RaiseWish(id, wish.EmploymentId));
            else if (saved.Percent == percent && saved.Note == note)
                continue;
            (saved.Percent, saved.Note, saved.ByName) = (percent, note, user.DisplayName);
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<Guid> BeginAsync(RaiseRoundBody body, CancellationToken ct)
    {
        user.RequireRole(Roles.Payroll);
        if (await db.Set<RaiseRound>().AnyAsync(r => r.State != RaiseState.Sent, ct))
            throw new ConflictException("Finish the raise that is open first.");
        var round = new RaiseRound();
        round.Set(body);
        db.Add(round);
        var managers = (await employees.EveryoneAsync(ct)).Select(p => p.ManagerId).OfType<Guid>().Distinct().ToList();
        await notifications.SendAsync(new("RaiseOpen", "", round.Name, Page), managers, ct);
        await db.SaveChangesAsync(ct);
        return round.Id;
    }

    public async Task MoveAsync(Guid id, RaiseState to, CancellationToken ct)
    {
        user.RequireRole(Roles.Payroll);
        var round = await RoundAsync(id, ct);
        if (round.State == RaiseState.Sent || to == RaiseState.Sent)
            throw new ConflictException("The salaries wait for approval already.");
        round.State = to;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Turns the percentages into new salaries, and asks for all of them at once.</summary>
    public async Task<Guid> SendAsync(Guid id, CancellationToken ct)
    {
        user.RequireRole(Roles.Payroll);
        var round = await RoundAsync(id, ct);
        var back = round.State == RaiseState.Sent ? await StatusAsync(round, ct) : null;
        if (round.State == RaiseState.Proposing || (round.State == RaiseState.Sent && back is not (RequestStatus.Returned or RequestStatus.Rejected or RequestStatus.Withdrawn)))
            throw new ConflictException(round.State == RaiseState.Sent ? "The salaries wait for approval already." : "Close the proposals of the managers first.");
        var rows = (await RowsAsync(round, ct)).Where(r => r.NewGross > r.Gross).ToList();
        if (rows.Count == 0)
            throw new DomainException("raise.none", "Nobody gets a raise yet.");
        var pay = await salaries.LatestAsync(rows.Select(r => r.EmploymentId).ToList(), ct);
        var wishes = rows.Select(r => new SalaryWish(r.EmploymentId, pay[r.EmploymentId].StructureId, r.NewGross!.Value, round.From, pay[r.EmploymentId].Lines.Where(l => l.IsExtra).Select(l => new ExtraPay(l.ComponentId, l.Amount)).ToList())).ToList();
        round.RequestId = await salaries.SubmitAsync(new SalaryBody(wishes, round.Name), back == RequestStatus.Returned ? round.RequestId : null, ct);
        round.State = RaiseState.Sent;
        await db.SaveChangesAsync(ct);
        return round.RequestId.Value;
    }

    public async Task<RequestStatus?> StatusAsync(RaiseRound round, CancellationToken ct) =>
        round.RequestId is { } request && (await workflow.StatusesAsync([request], ct)).TryGetValue(request, out var status) ? status : null;

    private async Task<bool> CameBackAsync(RaiseRound round, CancellationToken ct) => await StatusAsync(round, ct) is RequestStatus.Returned or RequestStatus.Rejected or RequestStatus.Withdrawn;
}

internal static class RaiseEndpoints
{
    private sealed record StateBody(RaiseState State);

    public static void MapRaises(this RouteGroupBuilder raises)
    {
        raises.MapGet("/", async (HrmsDbContext db, RaiseService service, IRatings ratings, IEmployeeDirectory employees, ICurrentUser user, CancellationToken ct) =>
        {
            var sees = user.SeesSalaries();
            if (!sees && !(user.EmploymentId is { } me && await employees.HasReportsAsync(me, ct)))
                throw new ForbiddenException("Only managers and payroll plan raises.");
            var list = new List<object>();
            foreach (var r in await db.Set<RaiseRound>().AsNoTracking().OrderByDescending(r => r.From).ToListAsync(ct))
                list.Add(new { r.Id, r.Name, r.From, r.Due, r.BudgetPercent, r.RoundTo, r.MinServiceMonths, r.Guide, r.State, r.RequestId, Request = await service.StatusAsync(r, ct) });
            var latest = await ratings.LatestAsync(ct);
            return new { Rounds = list, latest?.Cycle, Scale = latest?.Scale ?? [] };
        });
        raises.MapPost("/", async (RaiseRoundBody body, RaiseService service, CancellationToken ct) => Results.Json(new { Id = await service.BeginAsync(body, ct) }, statusCode: StatusCodes.Status201Created));
        raises.MapPut("/{id:guid}", async (Guid id, RaiseRoundBody body, HrmsDbContext db, RaiseService service, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll);
            var round = await service.RoundAsync(id, ct);
            if (round.State == RaiseState.Sent)
                throw new ConflictException("The salaries wait for approval already.");
            round.Set(body);
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });
        raises.MapGet("/{id:guid}/people", async (Guid id, RaiseService service, CancellationToken ct) => await service.RowsAsync(await service.RoundAsync(id, ct), ct));
        raises.MapPut("/{id:guid}/people", async (Guid id, List<RaiseWishBody> body, RaiseService service, CancellationToken ct) =>
        {
            await service.SaveAsync(id, body, ct);
            return new { Id = id };
        });
        raises.MapPost("/{id:guid}/state", async (Guid id, StateBody body, RaiseService service, CancellationToken ct) =>
        {
            await service.MoveAsync(id, body.State, ct);
            return new { Id = id };
        });
        raises.MapPost("/{id:guid}/submit", async (Guid id, RaiseService service, CancellationToken ct) => Results.Accepted(value: new { RequestId = await service.SendAsync(id, ct) }));
        raises.MapGet("/{id:guid}/people.xlsx", async (Guid id, RaiseService service, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll, Roles.HrHead);
            return Excel.File("raises", ["Employee no", "Name", "Department", "Position", "Grade", "Rating", "Gross now", "Percent", "New gross", "Lowest", "Highest", "Reason", "Proposed by"],
                (await service.RowsAsync(await service.RoundAsync(id, ct), ct)).Select(r => (object?[])[r.EmployeeNo, r.Name, r.Department, r.Position, r.Grade, r.RatingName, r.Gross, r.Percent, r.NewGross, r.Lowest, r.Highest, r.Note, r.ByName]));
        });
    }
}

/// <summary>Managers propose until the day that payroll named.</summary>
internal sealed class DueRaises(HrmsDbContext db, ICurrentUser user, IEmployeeDirectory employees) : IOpenMatters
{
    public async Task<IReadOnlyList<Matter>> MattersAsync(DateOnly until, CancellationToken ct)
    {
        if (user.EmploymentId is not { } me || await db.Set<RaiseRound>().AsNoTracking().FirstOrDefaultAsync(r => r.State == RaiseState.Proposing && r.Due <= until, ct) is not { } round)
            return [];
        var team = await employees.TeamAsync(me, ct);
        var missing = team.Count - await db.Set<RaiseWish>().CountAsync(w => w.RoundId == round.Id && team.Contains(w.EmploymentId), ct);
        return missing > 0 ? [new Matter("Raise", round.Name, null, null, round.Due, "/raises", missing)] : [];
    }
}
