using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Engagement;

/// <summary>Thanks from one person to others, for something that shows a value of the company.</summary>
public sealed class Recognition(Guid fromId, string valueCode, string text, bool isPublic, DateTimeOffset at) : TenantEntity
{
    public Guid FromId { get; private set; } = fromId;
    public string ValueCode { get; private set; } = valueCode;
    public string Text { get; private set; } = text;

    /// <summary>Everybody can read it. Otherwise only the two sides, the managers of the thanked people and HR.</summary>
    public bool IsPublic { get; private set; } = isPublic;
    public DateTimeOffset At { get; private set; } = at;
    public bool IsRemoved { get; internal set; }
    public string? RemovedWhy { get; internal set; }
}

public sealed class RecognitionPerson(Guid recognitionId, Guid employmentId) : TenantEntity, INotAudited
{
    public Guid RecognitionId { get; private set; } = recognitionId;
    public Guid EmploymentId { get; private set; } = employmentId;
}

/// <summary>Somebody applauds it.</summary>
public sealed class Applause(Guid recognitionId, Guid employmentId) : TenantEntity, INotAudited
{
    public Guid RecognitionId { get; private set; } = recognitionId;
    public Guid EmploymentId { get; private set; } = employmentId;
}

public sealed record RecognitionBody(List<Guid>? EmploymentIds, string ValueCode, string Text, bool IsPublic);

public sealed class RecognitionService(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, People people, INotifications notifications)
{
    private const string Page = "/engagement?tab=recognition";

    public async Task<Guid> ThankAsync(RecognitionBody body, CancellationToken ct)
    {
        var (me, everyone, settings) = (await people.MeAsync(ct), await people.EveryoneAsync(ct), await people.SettingsAsync(ct));
        var thanked = (body.EmploymentIds ?? []).Distinct().ToList();
        if (thanked.Count is < 1 or > 20 || thanked.Contains(me.Id) || !thanked.All(everyone.ContainsKey))
            throw new DomainException("recognition.people", "Choose 1 to 20 colleagues who work here today, not yourself.");
        if (!settings.Values.Any(v => v.Code == body.ValueCode && !v.IsRetired))
            throw new DomainException("recognition.value", "Choose a value of the company.");
        var text = Words.Text(body.Text, 1000);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"thanks:{me.Id}", ct);
        var since = calendar.Moment(calendar.Today.ToDateTime(default));
        if (await db.Set<Recognition>().CountAsync(r => r.FromId == me.Id && r.At >= since, ct) >= settings.ThanksPerDay)
            throw new DomainException("recognition.limit", "You have reached the number of recognitions for one day.");
        var recognition = new Recognition(me.Id, body.ValueCode, text, body.IsPublic, calendar.Now);
        db.Add(recognition);
        db.AddRange(thanked.Select(p => new RecognitionPerson(recognition.Id, p)));
        await notifications.SendAsync(new("Recognised", "", me.FullName, Page), thanked, ct);
        foreach (var manager in thanked.Select(p => (everyone[p].ManagerId, everyone[p].FullName)).Where(m => m.ManagerId is { } id && id != me.Id && !thanked.Contains(id)).DistinctBy(m => m.ManagerId))
            await notifications.SendAsync(new("TeamRecognised", me.FullName, manager.FullName, Page), [manager.ManagerId!.Value], ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return recognition.Id;
    }

    /// <summary>What the caller may read, the newest first.</summary>
    public async Task<IQueryable<Recognition>> VisibleAsync(CancellationToken ct)
    {
        var all = db.Set<Recognition>().AsNoTracking().Where(r => !r.IsRemoved);
        if (user.IsHr())
            return all;
        var me = user.EmploymentId ?? default;
        var mine = (await people.EveryoneAsync(ct)).Values.Where(p => p.ManagerId == me || p.Id == me).Select(p => p.Id).ToList();
        return all.Where(r => r.IsPublic || r.FromId == me || db.Set<RecognitionPerson>().Any(p => p.RecognitionId == r.Id && mine.Contains(p.EmploymentId)));
    }

    public async Task<bool> ApplaudAsync(Guid id, CancellationToken ct)
    {
        var me = await people.MeAsync(ct);
        if (!await (await VisibleAsync(ct)).AnyAsync(r => r.Id == id, ct))
            throw new NotFoundException("Recognition");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"applause:{me.Id}", ct);
        var had = await db.Set<Applause>().SingleOrDefaultAsync(a => a.RecognitionId == id && a.EmploymentId == me.Id, ct);
        if (had is null)
            db.Add(new Applause(id, me.Id));
        else
            db.Remove(had);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return had is null;
    }

    /// <summary>For the one who wrote it, and for HR when something should not stand there.</summary>
    public async Task RemoveAsync(Guid id, string? why, CancellationToken ct)
    {
        var recognition = await db.Set<Recognition>().SingleOrDefaultAsync(r => r.Id == id && !r.IsRemoved, ct) ?? throw new NotFoundException("Recognition");
        if (recognition.FromId != user.EmploymentId)
        {
            people.RequireHr();
            Words.Text(why, 500);
        }
        (recognition.IsRemoved, recognition.RemovedWhy) = (true, Words.Optional(why, 500));
        await db.SaveChangesAsync(ct);
    }
}
