using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Engagement;

public enum ActionState { Open, Done, Dropped }
public enum ActionSource { None, Survey, Suggestion }

public sealed record ActionNote(DateOnly On, string By, int Percent, string Text);

/// <summary>What the company does about what it has heard. A survey without this teaches people not to answer the next one.</summary>
public sealed class ActionItem(ActionSource source, Guid? sourceId) : TenantEntity
{
    public ActionSource Source { get; private set; } = source;
    public Guid? SourceId { get; private set; } = sourceId;
    public string Title { get; internal set; } = "";
    public string? Text { get; internal set; }
    public Theme Theme { get; internal set; }
    public Guid OwnerId { get; internal set; }
    public DateOnly Due { get; internal set; }
    public ActionState State { get; internal set; } = ActionState.Open;
    public int Percent { get; internal set; }

    /// <summary>Everybody can see that something is being done.</summary>
    public bool IsPublic { get; internal set; }
    public List<ActionNote> Notes { get; internal set; } = [];
    public DateOnly? RemindedOn { get; internal set; }
}

public sealed record ActionBody(ActionSource Source, Guid? SourceId, string Title, string? Text, Theme Theme, Guid OwnerId, DateOnly Due, bool IsPublic);
public sealed record ActionProgressBody(int Percent, ActionState State, string? Note);

public sealed class ActionService(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, People people, INotifications notifications, IAccountDirectory accounts) : IBackgroundWork
{
    private const string Page = "/engagement?tab=actions";

    public async Task<Guid> SaveAsync(Guid? id, ActionBody body, CancellationToken ct)
    {
        people.RequireHr();
        var (title, text) = (Words.Text(body.Title), Words.Optional(body.Text, 2000));
        if (!(await people.EveryoneAsync(ct)).ContainsKey(body.OwnerId))
            throw new DomainException("action.owner", "Choose somebody who works here today.");
        ActionItem action;
        if (id is { } old)
        {
            action = await FindAsync(old, ct);
            if (action.State != ActionState.Open)
                throw new DomainException("action.closed", "This action is finished.");
        }
        else
        {
            var known = body.Source switch
            {
                ActionSource.None => body.SourceId is null,
                ActionSource.Survey => await db.Set<Survey>().AnyAsync(s => s.Id == body.SourceId, ct),
                _ => await db.Set<Suggestion>().AnyAsync(s => s.Id == body.SourceId, ct),
            };
            action = known ? new ActionItem(body.Source, body.SourceId) : throw new NotFoundException("Source");
            db.Add(action);
        }
        if (action.Due != body.Due && body.Due < calendar.Today)
            throw new DomainException("action.due", "The last day must lie ahead.");
        if (action.OwnerId != body.OwnerId)
            await notifications.SendAsync(new("ActionGiven", "", title, Page), [body.OwnerId], ct);
        if (action.Due != body.Due)
            action.RemindedOn = null;
        (action.Title, action.Text, action.Theme, action.OwnerId, action.Due, action.IsPublic) = (title, text, body.Theme, body.OwnerId, body.Due, body.IsPublic);
        await db.SaveChangesAsync(ct);
        return action.Id;
    }

    /// <summary>For its owner and for HR.</summary>
    public async Task ReportAsync(Guid id, ActionProgressBody body, CancellationToken ct)
    {
        var action = await FindAsync(id, ct);
        if (action.OwnerId != user.EmploymentId)
            people.RequireHr();
        if (action.State != ActionState.Open)
            throw new DomainException("action.closed", "This action is finished.");
        if (body.Percent is < 0 or > 100 || (body.State == ActionState.Dropped && string.IsNullOrWhiteSpace(body.Note)))
            throw new DomainException("action.progress", "Give 0 to 100 percent, and a reason when it is dropped.");
        (action.State, action.Percent) = (body.State, body.State == ActionState.Done ? 100 : body.Percent);
        action.Notes = [.. action.Notes, new(calendar.Today, user.DisplayName, action.Percent, Words.Optional(body.Note, 1000) ?? "")];
        if (action.Notes.Count > 200)
            throw new DomainException("action.progress", "Give 0 to 100 percent, and a reason when it is dropped.");
        await db.SaveChangesAsync(ct);
    }

    private async Task<ActionItem> FindAsync(Guid id, CancellationToken ct) => await db.Set<ActionItem>().SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw new NotFoundException("Action");

    /// <summary>When the last day has passed, the owner and HR hear of it once.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        var today = calendar.Today;
        var late = await db.Set<ActionItem>().Where(a => a.State == ActionState.Open && a.Due < today && a.RemindedOn == null).ToListAsync(ct);
        if (late.Count == 0)
            return;
        var hr = (await accounts.FindAsync([], [Roles.HrAdmin, Roles.HrHead], ct)).Select(a => a.UserId).ToList();
        foreach (var action in late)
        {
            action.RemindedOn = today;
            notifications.Send(new("ActionLate", "", action.Title, Page), [.. hr, .. (await accounts.FindAsync([action.OwnerId], [], ct)).Select(a => a.UserId)]);
        }
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }
}
