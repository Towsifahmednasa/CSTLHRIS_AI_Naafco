using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Records;

public sealed record HoldBody(Guid EmploymentId, string? Reason);
public sealed record RuleBody(int? Months);
public sealed record DeleteBody(int Expected);

public sealed class LegalHolds(HrmsDbContext db) : ILegalHolds
{
    public async Task<IReadOnlySet<Guid>> HeldAsync(CancellationToken ct) => (await db.Set<LegalHold>().Where(h => h.LiftedOn == null).Select(h => h.EmploymentId).ToListAsync(ct)).ToHashSet();
}

/// <summary>What is kept how long. Nothing is deleted by itself: the head of HR sees how much it is, and says so.</summary>
public sealed class RetentionService(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IEnumerable<IRetention> keepers, ILegalHolds holds)
{
    public async Task<object> StateAsync(CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin, Roles.HrHead);
        var (rules, held, state) = (await db.Set<RetentionRule>().AsNoTracking().ToDictionaryAsync(r => r.Kind, r => r.Months, ct), await holds.HeldAsync(ct), new List<object>());
        foreach (var (keeper, kind) in keepers.SelectMany(k => k.Kinds.Select(kind => (k, kind))))
        {
            DateOnly? before = rules.TryGetValue(kind, out var months) ? calendar.Today.AddMonths(-months) : null;
            state.Add(new { Kind = kind, Months = before is null ? null : (int?)months, Before = before, Count = before is { } day ? await keeper.CountAsync(kind, day, held, ct) : 0 });
        }
        return new
        {
            Kinds = state, CanDelete = user.IsInRole(Roles.HrHead),
            Runs = (await db.Set<RetentionRun>().AsNoTracking().OrderByDescending(r => r.At).Take(50).ToListAsync(ct)).Select(r => new { r.Id, r.Kind, r.Before, r.Count, r.By, At = calendar.Local(r.At) }),
        };
    }

    public async Task SetAsync(string kind, int? months, CancellationToken ct)
    {
        user.RequireRole(Roles.HrHead);
        Find(kind);
        if (months is < 6 or > 1200)
            throw new DomainException("retention.months", "Keep it for 6 months or longer.");
        var rule = await db.Set<RetentionRule>().SingleOrDefaultAsync(r => r.Kind == kind, ct);
        if (months is { } some && rule is null)
            db.Add(new RetentionRule(kind, some));
        else if (months is { } other)
            rule!.Months = other;
        else if (rule is not null)
            db.Remove(rule);
        await db.SaveChangesAsync(ct);
    }

    /// <param name="expected">How many the person was shown. If it is another number now, they look again.</param>
    public async Task<int> DeleteAsync(string kind, int expected, CancellationToken ct)
    {
        user.RequireRole(Roles.HrHead);
        var keeper = Find(kind);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync("retention", ct);
        var rule = await db.Set<RetentionRule>().SingleOrDefaultAsync(r => r.Kind == kind, ct) ?? throw new DomainException("retention.rule", "Say first how long it is kept.");
        var (before, held) = (calendar.Today.AddMonths(-rule.Months), await holds.HeldAsync(ct));
        if (await keeper.CountAsync(kind, before, held, ct) != expected)
            throw new ConflictException("The number has changed. Look again.");
        var count = await keeper.DeleteAsync(kind, before, held, ct);
        db.Add(new RetentionRun(kind, before, count, user.DisplayName, calendar.Now));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return count;
    }

    private IRetention Find(string kind) => keepers.FirstOrDefault(k => k.Kinds.Contains(kind)) ?? throw new NotFoundException("Kind");
}

/// <summary>What this module itself keeps: letters of people who left, replaced versions, and the log.</summary>
internal sealed class OwnRetention(HrmsDbContext db, BusinessCalendar calendar, IEmployeeDirectory employees) : IRetention
{
    public IReadOnlyList<string> Kinds => ["letters", "documentVersions", "accessLog"];

    public async Task<int> CountAsync(string kind, DateOnly before, IReadOnlySet<Guid> held, CancellationToken ct) => kind switch
    {
        "letters" => await (await LettersAsync(before, held, ct)).CountAsync(ct), "documentVersions" => await Versions(before).CountAsync(ct), _ => await Log(before, held).CountAsync(ct),
    };

    public async Task<int> DeleteAsync(string kind, DateOnly before, IReadOnlySet<Guid> held, CancellationToken ct) => kind switch
    {
        "letters" => await (await LettersAsync(before, held, ct)).ExecuteDeleteAsync(ct), "documentVersions" => await Versions(before).ExecuteDeleteAsync(ct), _ => await Log(before, held).ExecuteDeleteAsync(ct),
    };

    private async Task<IQueryable<Letter>> LettersAsync(DateOnly before, IReadOnlySet<Guid> held, CancellationToken ct)
    {
        var left = (await employees.LeftBeforeAsync(before, ct)).Except(held).ToList();
        return db.Set<Letter>().Where(l => left.Contains(l.EmploymentId));
    }

    private IQueryable<DocumentVersion> Versions(DateOnly before)
    {
        var moment = calendar.Moment(before.ToDateTime(default));
        return db.Set<DocumentVersion>().Where(v => v.ReplacedAt < moment);
    }

    private IQueryable<DocumentAccess> Log(DateOnly before, IReadOnlySet<Guid> held)
    {
        var moment = calendar.Moment(before.ToDateTime(default));
        return db.Set<DocumentAccess>().Where(a => a.At < moment && (a.EmploymentId == null || !held.Contains(a.EmploymentId.Value)));
    }
}
