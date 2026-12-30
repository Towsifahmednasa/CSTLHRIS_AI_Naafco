using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Payroll;

public enum BenefitKind { Health, Life, Accident, Meal, Transport, Phone, Childcare, Pension, Other }

/// <param name="Provider">The insurer or the supplier.</param>
/// <param name="Cover">Up to how much it pays, where it is an insurance.</param>
/// <param name="EmployeeShare">What is kept back from the salary each month.</param>
/// <param name="EmployerShare">What the company pays each month.</param>
/// <param name="PerRelative">What each member of the family adds to the share of the employee.</param>
/// <param name="MaxRelatives">None: only the employee.</param>
/// <param name="MinRank">From this rank of the grade on. Zero: everybody.</param>
/// <param name="NeedsYes">Somebody in payroll confirms each wish. Otherwise it starts at once.</param>
public sealed record BenefitRules(
    string Name, string? NameBn, BenefitKind Kind, string? Provider = null, string? PolicyNo = null, DateOnly? From = null, DateOnly? Until = null, string? About = null, string? AboutBn = null, decimal? Cover = null,
    decimal EmployeeShare = 0, decimal EmployerShare = 0, decimal PerRelative = 0, int MaxRelatives = 0, int MinServiceMonths = 0, int MinRank = 0, bool NeedsYes = true, bool IsActive = true)
{
    public BenefitRules Checked()
    {
        static bool IsMoney(decimal? amount) => amount is null || (amount is >= 0 and <= 1_000_000_000 && amount == Money.Round(amount.Value));
        if (!Enum.IsDefined(Kind) || !IsMoney(Cover) || !IsMoney(EmployeeShare) || !IsMoney(EmployerShare) || !IsMoney(PerRelative) || MaxRelatives is < 0 or > 20 || MinServiceMonths is < 0 or > 600
            || MinRank is < 0 or > 1000 || Until < From || About?.Length > 1000 || AboutBn?.Length > 1000)
            throw new DomainException("benefit.rules", "Check the amounts, the days and the limits.");
        return this with { Name = PayrollModule.Text(Name), NameBn = PayrollModule.Optional(NameBn), Provider = PayrollModule.Optional(Provider), PolicyNo = PayrollModule.Optional(PolicyNo) };
    }
}

public sealed class BenefitPlan : TenantEntity
{
    private BenefitPlan() { }
    public BenefitPlan(string code, BenefitRules rules) => (Code, Rules) = (code, rules.Checked());

    public string Code { get; private set; } = "";
    public BenefitRules Rules { get; private set; } = null!;
    public void Set(BenefitRules rules) => Rules = rules.Checked();
}

public enum MembershipState { Asked, Active, Declined, Ended }

/// <summary>That somebody has a benefit, from one month to another.</summary>
[Confidential(Roles.Payroll, Roles.HrHead)]
public sealed class BenefitMember(Guid planId, Guid employmentId, DateOnly from) : TenantEntity
{
    public Guid PlanId { get; private set; } = planId;
    public Guid EmploymentId { get; private set; } = employmentId;
    /// <summary>The first day of a month. The shares are always for whole months.</summary>
    public DateOnly From { get; internal set; } = from;
    /// <summary>The last day of the last month.</summary>
    public DateOnly? Until { get; internal set; }
    public MembershipState State { get; internal set; }
    [Sensitive] public List<Relative> Relatives { get; internal set; } = [];
    public string? MemberNo { get; internal set; }
    public string? Note { get; internal set; }

    public bool IsIn(DateOnly month) => State is MembershipState.Active or MembershipState.Ended && From <= month && (Until is null || Until >= month);
}

/// <summary>What a benefit costs somebody in one month.</summary>
public sealed record BenefitDue(Guid MemberId, string Name, decimal Employee, decimal Employer);

public sealed class BenefitService(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IEmployeeDirectory employees, IFamily family, INotifications notifications)
{
    private const string Page = "/benefits";

    public async Task<ILookup<Guid, BenefitDue>> DueAsync(DateOnly month, CancellationToken ct)
    {
        var plans = await db.Set<BenefitPlan>().AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Rules, ct);
        var members = await db.Set<BenefitMember>().AsNoTracking().Where(m => m.From <= month && (m.Until == null || m.Until >= month)).OrderBy(m => m.Id).ToListAsync(ct);
        return members.Where(m => m.IsIn(month) && IsOffered(plans[m.PlanId], month)).ToLookup(m => m.EmploymentId, m => Cost(m.Id, plans[m.PlanId], m.Relatives.Count));
    }

    public static BenefitDue Cost(Guid memberId, BenefitRules rules, int relatives) => new(memberId, rules.Name, rules.EmployeeShare + rules.PerRelative * relatives, rules.EmployerShare);

    private static bool IsOffered(BenefitRules rules, DateOnly month) => (rules.From is null || rules.From <= month.AddMonths(1).AddDays(-1)) && (rules.Until is null || rules.Until >= month);

    /// <summary>Why somebody cannot have a benefit. Null: they can.</summary>
    public static string? Hindrance(BenefitRules rules, EmployeeInfo person, DateOnly from) =>
        !rules.IsActive || !IsOffered(rules, from) ? "closed" : person.GradeRank < rules.MinRank ? "grade" : person.HireDate.AddMonths(rules.MinServiceMonths) > from.AddMonths(1).AddDays(-1) ? "service" : null;

    public async Task<Guid> JoinAsync(Guid planId, Guid? employmentId, DateOnly from, IReadOnlyList<string>? relatives, string? note, CancellationToken ct)
    {
        var who = employmentId ?? user.EmploymentId ?? throw new ForbiddenException("Only an employee can do this.");
        var isOwn = who == user.EmploymentId;
        if (!isOwn)
            user.RequireRole(Roles.Payroll);
        var plan = await db.Set<BenefitPlan>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == planId, ct) ?? throw new NotFoundException("Benefit");
        var person = await employees.GetVisibleAsync(who, calendar.Today, ct);
        var month = PayrollModule.MonthOf(from);
        if (month < PayrollModule.MonthOf(calendar.Today).AddMonths(isOwn ? 0 : -12) || month > calendar.Today.AddMonths(12))
            throw new DomainException("benefit.month", "Choose this month or a later one.");
        if (Hindrance(plan.Rules, person, month) is { } why)
            throw new DomainException("benefit." + why, why switch
            {
                "grade" => "This benefit is for higher grades.", "service" => $"This benefit begins after {plan.Rules.MinServiceMonths} months of service.", _ => "This benefit is not offered in this month.",
            });
        // The names come from the family that is on record, so that nobody is insured who is not in it.
        var known = await family.OfAsync(who, ct);
        var chosen = (relatives ?? []).Distinct().Select(n => known.FirstOrDefault(k => k.Name == n) ?? throw new DomainException("benefit.family", "Add this person to the family in the personal details first.")).ToList();
        if (chosen.Count > plan.Rules.MaxRelatives)
            throw new DomainException("benefit.too_many", $"At most {plan.Rules.MaxRelatives} members of the family can join.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync("benefits", ct);
        if (await db.Set<BenefitMember>().AnyAsync(m => m.PlanId == planId && m.EmploymentId == who && (m.State == MembershipState.Asked || (m.State != MembershipState.Declined && (m.Until == null || m.Until >= month))), ct))
            throw new ConflictException("This benefit is already there or asked for.");
        var member = new BenefitMember(planId, who, month)
        {
            Relatives = chosen, Note = PayrollModule.Optional(note), State = isOwn && plan.Rules.NeedsYes ? MembershipState.Asked : MembershipState.Active,
        };
        db.Add(member);
        if (!isOwn)
            await notifications.SendAsync(new("BenefitActive", "", plan.Rules.Name, Page), [who], ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return member.Id;
    }

    /// <summary>Somebody else than the one who asked says yes or no.</summary>
    public Task DecideAsync(Guid id, bool isYes, string? memberNo, string? note, CancellationToken ct) => ChangeAsync(id, async (member, plan) =>
    {
        user.RequireRole(Roles.Payroll);
        if (member.EmploymentId == user.EmploymentId)
            throw new ForbiddenException("Somebody else has to do this for you.");
        if (member.State != MembershipState.Asked)
            throw new ConflictException("This was decided already.");
        (member.State, member.MemberNo, member.Note) = (isYes ? MembershipState.Active : MembershipState.Declined, PayrollModule.Optional(memberNo), PayrollModule.Optional(note) ?? member.Note);
        await notifications.SendAsync(new(isYes ? "BenefitActive" : "BenefitDeclined", "", plan.Name, Page), [member.EmploymentId], ct);
    }, ct);

    public Task SetNumberAsync(Guid id, string? memberNo, CancellationToken ct) => ChangeAsync(id, (member, _) =>
    {
        user.RequireRole(Roles.Payroll);
        member.MemberNo = PayrollModule.Optional(memberNo);
        return Task.CompletedTask;
    }, ct);

    /// <summary>Ends it with a month. A wish that was not decided is simply taken back.</summary>
    public Task EndAsync(Guid id, DateOnly month, CancellationToken ct) => ChangeAsync(id, async (member, plan) =>
    {
        var isOwn = member.EmploymentId == user.EmploymentId;
        if (!isOwn)
            user.RequireRole(Roles.Payroll);
        if (member.State == MembershipState.Asked)
        {
            db.Remove(member);
            return;
        }
        var last = PayrollModule.MonthOf(month).AddMonths(1).AddDays(-1);
        if (member.State != MembershipState.Active)
            throw new ConflictException("This benefit has ended already.");
        if (last < member.From || (isOwn && last < calendar.Today))
            throw new DomainException("benefit.month", "Choose this month or a later one.");
        (member.State, member.Until) = (MembershipState.Ended, last);
        if (!isOwn)
            await notifications.SendAsync(new("BenefitEnded", "", plan.Name, Page), [member.EmploymentId], ct);
    }, ct);

    private async Task ChangeAsync(Guid id, Func<BenefitMember, BenefitRules, Task> change, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync("benefits", ct);
        var member = await db.Set<BenefitMember>().SingleOrDefaultAsync(m => m.Id == id, ct);
        if (member is null || (member.EmploymentId != user.EmploymentId && !user.SeesSalaries()))
            throw new NotFoundException("Benefit");
        await change(member, (await db.Set<BenefitPlan>().AsNoTracking().SingleAsync(p => p.Id == member.PlanId, ct)).Rules);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}

internal static class BenefitEndpoints
{
    private sealed record PlanBody(string Code, BenefitRules Rules);
    private sealed record JoinBody(Guid PlanId, Guid? EmploymentId, DateOnly From, List<string>? Relatives, string? Note);
    private sealed record DecideBody(bool IsYes, string? MemberNo, string? Note);
    private sealed record NumberBody(string? MemberNo);
    private sealed record EndBody(DateOnly Month);

    public static void MapBenefits(this RouteGroupBuilder benefits)
    {
        // What somebody has, and what they could have.
        benefits.MapGet("/mine", async (HrmsDbContext db, ICurrentUser user, IEmployeeDirectory employees, IFamily family, BusinessCalendar calendar, CancellationToken ct) =>
        {
            var me = await employees.GetVisibleAsync(user.EmploymentId ?? throw new ForbiddenException("Only an employee can do this."), calendar.Today, ct);
            var plans = await db.Set<BenefitPlan>().AsNoTracking().OrderBy(p => p.Code).ToListAsync(ct);
            var mine = await db.Set<BenefitMember>().AsNoTracking().Where(m => m.EmploymentId == me.Id).OrderByDescending(m => m.From).ToListAsync(ct);
            var month = PayrollModule.MonthOf(calendar.Today);
            return new
            {
                Family = (await family.OfAsync(me.Id, ct)).Select(f => new { f.Name, f.Relation }),
                Members = mine.Select(m => MemberOf(m, plans.Single(p => p.Id == m.PlanId).Rules, me.FullName, user.Language)),
                Plans = plans.Where(p => p.Rules.IsActive).Select(p => new
                {
                    p.Id, p.Code, p.Rules, Hindrance = BenefitService.Hindrance(p.Rules, me, month),
                    IsTaken = mine.Any(m => m.PlanId == p.Id && (m.State == MembershipState.Asked || (m.State != MembershipState.Declined && (m.Until is null || m.Until >= month)))),
                }).Where(p => p.Hindrance != "closed"),
            };
        });
        benefits.MapPost("/members", async (JoinBody body, BenefitService service, CancellationToken ct) =>
            Results.Json(new { Id = await service.JoinAsync(body.PlanId, body.EmploymentId, body.From, body.Relatives, body.Note, ct) }, statusCode: StatusCodes.Status201Created));
        benefits.MapPost("/members/{id:guid}/end", async (Guid id, EndBody body, BenefitService service, CancellationToken ct) =>
        {
            await service.EndAsync(id, body.Month, ct);
            return new { Id = id };
        });

        benefits.MapGet("/plans", async (HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll, Roles.HrHead);
            var month = PayrollModule.MonthOf(calendar.Today);
            var members = (await db.Set<BenefitMember>().AsNoTracking().ToListAsync(ct)).ToLookup(m => m.PlanId);
            return (await db.Set<BenefitPlan>().AsNoTracking().OrderBy(p => p.Code).ToListAsync(ct)).Select(p =>
            {
                var costs = members[p.Id].Where(m => m.IsIn(month)).Select(m => BenefitService.Cost(m.Id, p.Rules, m.Relatives.Count)).ToList();
                return new { p.Id, p.Code, p.Rules, Members = costs.Count, Asked = members[p.Id].Count(m => m.State == MembershipState.Asked), Employees = costs.Sum(c => c.Employee), Company = costs.Sum(c => c.Employer) };
            });
        });
        benefits.MapPost("/plans", (PlanBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) => PayrollModule.AddAsync(new BenefitPlan(PayrollModule.Text(body.Code), body.Rules), db, user, ct));
        benefits.MapPut("/plans/{id:guid}", (Guid id, BenefitRules body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) => PayrollModule.ChangeAsync<BenefitPlan>(id, p => p.Set(body), db, user, ct));

        benefits.MapGet("/members", async (HrmsDbContext db, ICurrentUser user, IEmployeeDirectory employees, CancellationToken ct) => await MembersAsync(db, user, employees, null, ct));
        benefits.MapPost("/members/{id:guid}/decide", async (Guid id, DecideBody body, BenefitService service, CancellationToken ct) =>
        {
            await service.DecideAsync(id, body.IsYes, body.MemberNo, body.Note, ct);
            return new { Id = id };
        });
        benefits.MapPut("/members/{id:guid}/number", async (Guid id, NumberBody body, BenefitService service, CancellationToken ct) =>
        {
            await service.SetNumberAsync(id, body.MemberNo, ct);
            return new { Id = id };
        });
        // For the insurer: everybody who is insured, one line each, with the family below.
        benefits.MapGet("/plans/{id:guid}/members.xlsx", async (Guid id, HrmsDbContext db, ICurrentUser user, IEmployeeDirectory employees, CancellationToken ct) =>
            Excel.File("benefit-members", ["Employee", "Member", "Relation", "Date of birth", "Member no.", "From", "Until", "State"],
                (await MembersAsync(db, user, employees, id, ct)).SelectMany(m => new[] { (m.Employee, "Self", (DateOnly?)null) }.Concat(m.Relatives.Select(r => (r.Name, r.Relation, r.BornOn)))
                    .Select(r => (object?[])[m.Employee, r.Item1, r.Item2, r.Item3, m.MemberNo, m.From, m.Until, m.State.ToString()]))));
    }

    private sealed record MemberRow(Guid Id, Guid PlanId, string Plan, Guid EmploymentId, string Employee, DateOnly From, DateOnly? Until, MembershipState State, List<Relative> Relatives, string? MemberNo, string? Note, decimal EmployeeShare, decimal EmployerShare);

    private static MemberRow MemberOf(BenefitMember m, BenefitRules rules, string name, string language)
    {
        var cost = BenefitService.Cost(m.Id, rules, m.Relatives.Count);
        return new(m.Id, m.PlanId, language == "bn" ? rules.NameBn ?? rules.Name : rules.Name, m.EmploymentId, name, m.From, m.Until, m.State, m.Relatives, m.MemberNo, m.Note, cost.Employee, cost.Employer);
    }

    private static async Task<List<MemberRow>> MembersAsync(HrmsDbContext db, ICurrentUser user, IEmployeeDirectory employees, Guid? planId, CancellationToken ct)
    {
        user.RequireRole(Roles.Payroll, Roles.HrHead);
        var plans = await db.Set<BenefitPlan>().AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Rules, ct);
        var members = await db.Set<BenefitMember>().AsNoTracking().Where(m => planId == null || m.PlanId == planId).OrderByDescending(m => m.From).ToListAsync(ct);
        var names = await employees.NamesAsync(members.Select(m => m.EmploymentId).Distinct().ToList(), ct);
        return members.OrderBy(m => m.State).ThenBy(m => names.GetValueOrDefault(m.EmploymentId)).Select(m => MemberOf(m, plans[m.PlanId], names.GetValueOrDefault(m.EmploymentId, ""), user.Language)).ToList();
    }
}

/// <summary>Wishes for a benefit wait for payroll until the month begins in which they should start.</summary>
internal sealed class AskedBenefits(HrmsDbContext db, ICurrentUser user, IEmployeeDirectory employees) : IOpenMatters
{
    public async Task<IReadOnlyList<Matter>> MattersAsync(DateOnly until, CancellationToken ct)
    {
        if (!user.IsInRole(Roles.Payroll))
            return [];
        var asked = await (from m in db.Set<BenefitMember>() join p in db.Set<BenefitPlan>() on m.PlanId equals p.Id
                           where m.State == MembershipState.Asked && m.From <= until select new { m.EmploymentId, m.From, p.Rules }).ToListAsync(ct);
        var names = await employees.NamesAsync(asked.Select(a => a.EmploymentId).Distinct().ToList(), ct);
        return asked.Select(a => new Matter("Benefit", user.Language == "bn" ? a.Rules.NameBn ?? a.Rules.Name : a.Rules.Name, names.GetValueOrDefault(a.EmploymentId), null, a.From, "/benefits?tab=members")).ToList();
    }
}
