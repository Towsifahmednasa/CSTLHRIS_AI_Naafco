using System.Security.Cryptography;
using System.Text;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Engagement;

public enum CaseState { Received, Investigating, Resolved, Closed, Withdrawn }
public enum Severity { Normal, High, Urgent }
public enum Finding { Upheld, PartlyUpheld, NotUpheld, NotProven, Settled }

/// <summary>
/// A grievance. Only the handlers read it, never one whom it concerns. Without a name, a key that the person keeps is the only way back to it.
/// </summary>
[Confidential(Roles.Cases, Roles.HrHead)]
public sealed class Case : TenantEntity, IFromAnybody
{
    private Case() { }

    public Case(string number, Guid? raisedById, byte[]? keyHash, string kindCode, Severity severity, string subject, string text, List<Guid> excluded, bool isForManagement, DateOnly on, DateOnly dueOn)
    {
        (Number, RaisedById, KeyHash, KindCode, Severity, Subject, Text, Excluded, IsForManagement, On, DueOn) = (number, raisedById, keyHash, kindCode, severity, subject, text, excluded, isForManagement, on, dueOn);
        HidesAuthor = IsAnonymous;
        if (IsAnonymous)
            HideTime();
    }

    public string Number { get; private set; } = "";
    public Guid? RaisedById { get; private set; }
    public byte[]? KeyHash { get; private set; }
    public string KindCode { get; internal set; } = "";
    public Severity Severity { get; internal set; }
    [Sensitive] public string Subject { get; private set; } = "";
    [Sensitive] public string Text { get; private set; } = "";

    /// <summary>The people it is about. They never get to see it, whatever their role.</summary>
    [Sensitive] public List<Guid> Excluded { get; private set; } = [];

    /// <summary>Nobody else was free to look into it.</summary>
    public bool IsForManagement { get; private set; }
    public DateOnly On { get; private set; }
    public DateOnly DueOn { get; internal set; }
    public CaseState State { get; internal set; } = CaseState.Received;
    public string? HandlerUserId { get; internal set; }
    public string? HandlerName { get; internal set; }
    public Finding? Finding { get; internal set; }
    [Sensitive] public string? Outcome { get; internal set; }
    public DateOnly? ResolvedOn { get; internal set; }
    public int Reopened { get; internal set; }
    public DateOnly? RemindedOn { get; internal set; }

    public bool IsAnonymous => RaisedById is null;
    public bool IsOver => State is CaseState.Closed or CaseState.Withdrawn;

    /// <summary>While the person who raised it without a name changes something. Not a column.</summary>
    public bool HidesAuthor { get; internal set; }
}

public enum CaseEntryKind { Message, Note, Step, Opened }

/// <summary>What was written and done in a case, in order. Notes and who opened it are only for the handlers.</summary>
public sealed class CaseEntry : TenantEntity, INotAudited
{
    private CaseEntry() { }

    public CaseEntry(Case about, int order, CaseEntryKind kind, bool isFromRaiser, string byName, DateTimeOffset at, string text, Guid? fileId = null)
    {
        (CaseId, Order, Kind, IsFromRaiser, ByName, At, Text, FileId) = (about.Id, order, kind, isFromRaiser, byName, at, text, fileId);
        if (isFromRaiser && about.IsAnonymous)
            HideTime();
    }

    public Guid CaseId { get; private set; }
    public int Order { get; private set; }
    public CaseEntryKind Kind { get; private set; }
    public bool IsFromRaiser { get; private set; }
    public string ByName { get; private set; } = "";
    public DateTimeOffset At { get; private set; }

    /// <summary>For a step its name, such as "Resolved".</summary>
    public string Text { get; private set; } = "";
    public Guid? FileId { get; private set; }
}

public sealed class CaseFile : TenantEntity, INotAudited
{
    public const int MaxBytes = 5 * 1024 * 1024;

    private CaseFile() { }

    public CaseFile(Case about, string name, string contentType, byte[] content, bool isFromRaiser)
    {
        (CaseId, Name, ContentType, Content) = (about.Id, name, contentType, content);
        if (isFromRaiser && about.IsAnonymous)
            HideTime();
    }

    public Guid CaseId { get; private set; }
    public string Name { get; private set; } = "";
    public string ContentType { get; private set; } = "";
    public byte[] Content { get; private set; } = [];
}

public sealed record CaseBody(string KindCode, Severity Severity, string Subject, string Text, List<Guid>? About, bool IsAnonymous);
public sealed record CaseWorkBody(string? KindCode, Severity? Severity, DateOnly? DueOn, string? HandlerUserId, CaseState? State, Finding? Finding, string? Outcome);
public sealed record CaseHandler(string UserId, string Name);

public sealed class CaseService(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, People people, INotifications notifications, IAccountDirectory accounts) : IBackgroundWork
{
    private const int MostReopened = 2;
    private static string Page(Guid id) => $"/engagement/cases/{id}";

    private bool IsHandler => user.IsInRole(Roles.Cases) || user.IsInRole(Roles.HrHead);

    /// <summary>Whether there may be cases for the caller to look into.</summary>
    public bool MayHandle => IsHandler || user.IsInRole(Roles.Management);

    private bool CanHandle(Case c) => (IsHandler || (c.IsForManagement && user.IsInRole(Roles.Management))) && !(user.EmploymentId is { } me && (c.RaisedById == me || c.Excluded.Contains(me)));

    /// <summary>The cases that the caller may look into. That others exist is not told.</summary>
    public async Task<List<Case>> ToHandleAsync(CancellationToken ct) => !MayHandle ? [] : (await db.Set<Case>().AsNoTracking().OrderByDescending(c => c.On).ThenByDescending(c => c.Number).ToListAsync(ct)).Where(CanHandle).ToList();

    public async Task<List<CaseHandler>> HandlersAsync(Case c, CancellationToken ct) => await HandlersAsync(c.RaisedById, c.Excluded, c.IsForManagement, ct);

    private async Task<List<CaseHandler>> HandlersAsync(Guid? raisedBy, List<Guid> excluded, bool forManagement, CancellationToken ct) =>
        (await accounts.FindAsync([], forManagement ? [Roles.Management, Roles.Cases, Roles.HrHead] : [Roles.Cases, Roles.HrHead], ct))
            .Where(a => a.EmploymentId is not { } who || (who != raisedBy && !excluded.Contains(who))).Select(a => new CaseHandler(a.UserId, a.Name)).ToList();

    /// <returns>The key is there only for a case without a name, and only this once.</returns>
    public async Task<(Guid Id, string Number, string? Key)> RaiseAsync(CaseBody body, CancellationToken ct)
    {
        var (me, settings, everyone) = (await people.MeAsync(ct), await people.SettingsAsync(ct), await people.EveryoneAsync(ct));
        if (!settings.CaseKinds.Any(k => k.Code == body.KindCode && !k.IsRetired))
            throw new DomainException("case.kind", "Choose what it is about.");
        if (body.IsAnonymous && !settings.AnonymousCases)
            throw new DomainException("case.name_needed", "Grievances are raised with a name in this company.");
        var about = (body.About ?? []).Distinct().ToList();
        if (about.Count > 20 || about.Contains(me.Id) || !about.All(everyone.ContainsKey))
            throw new DomainException("case.about", "Choose the people it is about from those who work here, not yourself.");
        var (subject, text) = (Words.Text(body.Subject), Words.Text(body.Text, 8000));
        // The person who raises it is no handler of it either. Without a name that cannot be kept in the case, so it is not checked there.
        var handlers = await HandlersAsync(me.Id, about, false, ct);
        var forManagement = handlers.Count == 0;
        if (forManagement && (handlers = await HandlersAsync(me.Id, about, true, ct)).Count == 0)
            throw new DomainException("case.no_handler", "Nobody is set up who could look into this case without being part of it. Please speak to the management.");
        var key = body.IsAnonymous ? NewKey() : null;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync("case-number", ct);
        var year = calendar.Today.Year;
        var prefix = $"G-{year}-";
        var last = await db.Set<Case>().Where(c => c.Number.StartsWith(prefix)).OrderByDescending(c => c.Number).Select(c => c.Number).FirstOrDefaultAsync(ct);
        var number = $"{prefix}{(last is null ? 0 : int.Parse(last[prefix.Length..])) + 1:0000}";
        var raised = new Case(number, body.IsAnonymous ? null : me.Id, key is null ? null : Hash(key), body.KindCode, body.Severity, subject, text, about, forManagement, calendar.Today, calendar.Today.AddDays(settings.CaseDays));
        db.Add(raised);
        notifications.Send(new("CaseNew", "", number, Page(raised.Id)), handlers.Select(h => h.UserId).ToList());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (raised.Id, number, key);
    }

    /// <summary>For those who look into it.</summary>
    public async Task<Case> OpenAsync(Guid id, CancellationToken ct)
    {
        var c = await db.Set<Case>().SingleOrDefaultAsync(c => c.Id == id, ct);
        if (c is null || !CanHandle(c))
            throw new NotFoundException("Case");
        return c;
    }

    /// <summary>Once a day for each person: who has read a case is part of it.</summary>
    public async Task NoteOpeningAsync(Case c, CancellationToken ct)
    {
        var since = calendar.Moment(calendar.Today.ToDateTime(default));
        if (await db.Set<CaseEntry>().AnyAsync(e => e.CaseId == c.Id && e.Kind == CaseEntryKind.Opened && e.ByName == user.DisplayName && e.At >= since, ct))
            return;
        await AddAsync(c, CaseEntryKind.Opened, false, "", null, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>For the one who raised it with their name.</summary>
    public async Task<Case> MineAsync(Guid id, CancellationToken ct) => await db.Set<Case>().SingleOrDefaultAsync(c => c.Id == id && c.RaisedById != null && c.RaisedById == user.EmploymentId, ct) ?? throw new NotFoundException("Case");

    /// <summary>For whoever holds the key, which says no more than that.</summary>
    public async Task<Case> ByKeyAsync(string? key, CancellationToken ct)
    {
        var hash = Hash((key ?? "").Replace("-", "").Replace(" ", "").ToUpperInvariant());
        var c = await db.Set<Case>().SingleOrDefaultAsync(c => c.KeyHash == hash, ct) ?? throw new DomainException("case.key", "No case belongs to this key.");
        c.HidesAuthor = true;
        return c;
    }

    public async Task WriteAsync(Case c, bool isRaiser, string? text, bool isNote, (string Name, byte[] Content)? file, CancellationToken ct)
    {
        if (c.IsOver)
            throw new DomainException("case.over", "This case is closed.");
        CaseFile? added = null;
        if (file is { } f)
        {
            var type = DocumentText.PictureTypeOf(f.Name, f.Content) ?? DocumentText.TypeOf(f.Name, f.Content);
            if (type is null || f.Content.Length is 0 or > CaseFile.MaxBytes || f.Name.Length > 200)
                throw new DomainException("case.file", "Choose a PDF, Word, text, JPG or PNG file of up to 5 MB.");
            if (await db.Set<CaseFile>().CountAsync(x => x.CaseId == c.Id, ct) >= 30)
                throw new DomainException("case.files", "A case can hold 30 files.");
            db.Add(added = new CaseFile(c, f.Name, type, f.Content, isRaiser));
        }
        await AddAsync(c, isNote && !isRaiser ? CaseEntryKind.Note : CaseEntryKind.Message, isRaiser, added is null ? Words.Text(text, 8000) : Words.Optional(text, 8000) ?? "", added?.Id, ct);
        if (isRaiser)
            await TellHandlersAsync("CaseMessage", c, ct);
        else if (!isNote)
            await TellRaiserAsync("CaseMessage", c, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>What a handler decides about the case itself.</summary>
    public async Task WorkAsync(Guid id, CaseWorkBody body, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"case:{id}", ct);
        var c = await OpenAsync(id, ct);
        if (c.IsOver || (c.State == CaseState.Resolved && body.State is not CaseState.Investigating))
            throw new DomainException("case.over", "This case is closed.");
        if (body.KindCode is { } kind && kind != c.KindCode)
            c.KindCode = (await people.SettingsAsync(ct)).CaseKinds.Any(k => k.Code == kind) ? kind : throw new DomainException("case.kind", "Choose what it is about.");
        c.Severity = body.Severity ?? c.Severity;
        if (body.DueOn is { } due && due != c.DueOn)
        {
            if (due < calendar.Today)
                throw new DomainException("action.due", "The last day must lie ahead.");
            (c.DueOn, c.RemindedOn) = (due, null);
        }
        if (body.HandlerUserId is { } to && to != c.HandlerUserId)
        {
            var handler = (await HandlersAsync(c, ct)).FirstOrDefault(h => h.UserId == to) ?? throw new DomainException("case.handler", "This person cannot look into this case.");
            (c.HandlerUserId, c.HandlerName) = (handler.UserId, handler.Name);
            await AddAsync(c, CaseEntryKind.Step, false, "Given:" + handler.Name, null, ct);
            if (to != user.UserId)
                notifications.Send(new("CaseGiven", "", c.Number, Page(c.Id)), [to]);
        }
        if (body.State is { } state && state != c.State)
        {
            if (state is not (CaseState.Investigating or CaseState.Resolved))
                throw new DomainException("case.state", "This step is not possible.");
            if (c.HandlerUserId is null)
                (c.HandlerUserId, c.HandlerName) = (user.UserId, user.DisplayName);
            if (state == CaseState.Resolved)
            {
                if (body.Finding is null)
                    throw new DomainException("case.finding", "Say what was found, and write the outcome for the person.");
                (c.Finding, c.Outcome, c.ResolvedOn) = (body.Finding, Words.Text(body.Outcome, 4000), calendar.Today);
            }
            c.State = state;
            await AddAsync(c, CaseEntryKind.Step, false, state.ToString(), null, ct);
            await TellRaiserAsync(state == CaseState.Resolved ? "CaseResolved" : "CaseBegun", c, ct);
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>The person accepts the outcome, does not accept it, or takes the case back.</summary>
    public async Task DecideAsync(Case c, CaseState to, string? why, CancellationToken ct)
    {
        var settings = await people.SettingsAsync(ct);
        switch (to)
        {
            case CaseState.Closed when c.State == CaseState.Resolved:
                break;
            case CaseState.Withdrawn when !c.IsOver && c.State != CaseState.Resolved:
                break;
            case CaseState.Investigating when CanReopen(c, settings):
                await AddAsync(c, CaseEntryKind.Message, true, Words.Text(why, 8000), null, ct);
                (c.Reopened, c.DueOn, c.RemindedOn) = (c.Reopened + 1, calendar.Today.AddDays(settings.CaseDays), null);
                break;
            default:
                throw new DomainException("case.state", "This step is not possible.");
        }
        c.State = to;
        await AddAsync(c, CaseEntryKind.Step, true, to == CaseState.Investigating ? "Reopened" : to.ToString(), null, ct);
        await TellHandlersAsync(to switch { CaseState.Closed => "CaseAccepted", CaseState.Withdrawn => "CaseWithdrawn", _ => "CaseReopened" }, c, ct);
        await db.SaveChangesAsync(ct);
    }

    public bool CanReopen(Case c, EngagementSettingsData settings) => c.State == CaseState.Resolved && c.Reopened < MostReopened && c.ResolvedOn!.Value.AddDays(settings.ReopenDays) >= calendar.Today;

    private async Task AddAsync(Case c, CaseEntryKind kind, bool isRaiser, string text, Guid? fileId, CancellationToken ct)
    {
        var stored = await db.Set<CaseEntry>().Where(e => e.CaseId == c.Id).MaxAsync(e => (int?)e.Order, ct) ?? 0;
        var added = db.ChangeTracker.Entries<CaseEntry>().Where(e => e.State == EntityState.Added && e.Entity.CaseId == c.Id).Select(e => e.Entity.Order).DefaultIfEmpty(0).Max();
        // Without a name not even the hour is kept: it would tell who was at work.
        var hidden = isRaiser && c.IsAnonymous;
        db.Add(new CaseEntry(c, Math.Max(stored, added) + 1, kind, isRaiser, hidden || (isRaiser && user.EmploymentId is null) ? "" : user.DisplayName, hidden ? calendar.Moment(calendar.Today.ToDateTime(default)) : calendar.Now, text, fileId));
    }

    private async Task TellRaiserAsync(string kind, Case c, CancellationToken ct)
    {
        if (c.RaisedById is { } raiser)
            await notifications.SendAsync(new(kind, "", c.Number, Page(c.Id)), [raiser], ct);
    }

    private async Task TellHandlersAsync(string kind, Case c, CancellationToken ct) =>
        await notifications.SendUnlessUnreadAsync(new(kind, "", c.Number, Page(c.Id)), c.HandlerUserId is { } one ? [one] : (await HandlersAsync(c, ct)).Select(h => h.UserId).ToList(), ct);

    /// <summary>Closes what was resolved long enough ago, and tells the handlers what is late.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        var (today, settings) = (calendar.Today, await people.SettingsAsync(ct));
        var before = today.AddDays(-settings.ReopenDays);
        foreach (var c in await db.Set<Case>().Where(c => c.State == CaseState.Resolved && c.ResolvedOn < before).ToListAsync(ct))
        {
            c.State = CaseState.Closed;
            await AddAsync(c, CaseEntryKind.Step, false, "Closed", null, ct);
        }
        foreach (var c in await db.Set<Case>().Where(c => (c.State == CaseState.Received || c.State == CaseState.Investigating) && c.DueOn < today && c.RemindedOn == null).ToListAsync(ct))
        {
            c.RemindedOn = today;
            await TellHandlersAsync("CaseLate", c, ct);
        }
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }

    /// <summary>Sixteen signs without those that look alike.</summary>
    private static string NewKey() => RandomNumberGenerator.GetString("ABCDEFGHJKMNPQRSTUVWXYZ23456789", 16);
    private static byte[] Hash(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));
}
