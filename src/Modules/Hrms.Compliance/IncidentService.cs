using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Compliance;

public sealed record IncidentBody(IncidentKind Kind, DateTime At, string Place, string Text, int Hurt, IncidentMore? More = null);
public sealed record IncidentActionBody(string? Id, string Text, Guid OwnerId, DateOnly Due);
public sealed record IncidentWorkBody(IncidentKind Kind, IncidentState State, Severity Severity, int Hurt, int LostDays, string? Cause, string? Result, List<IncidentActionBody>? Actions, IncidentMore? More = null);

public sealed class IncidentService(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IEmployeeDirectory employees, INotifications notifications, IAccountDirectory accounts, DutyService duties) : IBackgroundWork
{
    private static string Page(Guid id) => $"/compliance/incidents/{id}";

    public async Task<(Guid Id, string Number)> ReportAsync(IncidentBody body, CancellationToken ct)
    {
        if (!Enum.IsDefined(body.Kind) || body.At > calendar.LocalNow || body.At < calendar.LocalNow.AddYears(-5) || body.Hurt is < 0 or > 10_000)
            throw new DomainException("comp.incident", "Check what happened, when, and how many were hurt.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync("incident-number", ct);
        var prefix = $"I-{calendar.Today.Year}-";
        var last = await db.Set<Incident>().Where(i => i.Number.StartsWith(prefix)).OrderByDescending(i => i.Number.Length).ThenByDescending(i => i.Number).Select(i => i.Number).FirstOrDefaultAsync(ct);
        var incident = new Incident($"{prefix}{(last is null ? 0 : int.Parse(last[prefix.Length..])) + 1:0000}", body.Kind, body.At, Words.Text(body.Place), Words.Text(body.Text, 8000), user.EmploymentId, user.DisplayName) { Hurt = body.Hurt, More = (body.More ?? new()).Checked(), Severity = body.Hurt > 0 ? Severity.High : Severity.Medium };
        db.Add(incident);
        var officers = await accounts.FindAsync([], [Roles.Compliance, Roles.HrHead], ct);
        notifications.Send(new("IncidentNew", incident.Number, incident.Place, Page(incident.Id)), officers.Where(a => a.UserId != user.UserId).Select(a => a.UserId).ToList());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (incident.Id, incident.Number);
    }

    /// <summary>For those who look into it, whoever reported it, and whoever has something to do about it.</summary>
    public async Task<Incident> OpenAsync(Guid id, CancellationToken ct) => await db.Set<Incident>().SingleOrDefaultAsync(i => i.Id == id, ct) is { } i
        && (duties.IsOfficer || (user.EmploymentId is { } me && (i.ReportedById == me || i.Actions.Any(a => a.OwnerId == me)))) ? i : throw new NotFoundException("Incident");

    public async Task WorkAsync(Guid id, IncidentWorkBody body, CancellationToken ct)
    {
        duties.RequireOfficer();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"incident:{id}", ct);
        var i = await db.Set<Incident>().SingleOrDefaultAsync(i => i.Id == id, ct) ?? throw new NotFoundException("Incident");
        if (!Enum.IsDefined(body.Kind) || !Enum.IsDefined(body.State) || !Enum.IsDefined(body.Severity) || body.Hurt is < 0 or > 10_000 || body.LostDays is < 0 or > 100_000 || body.Actions?.Count > 50)
            throw new DomainException("comp.incident", "Check what happened, when, and how many were hurt.");
        var old = i.Actions.ToDictionary(a => a.Id);
        var people = (await employees.EveryoneAsync(ct)).Select(p => p.Id).ToHashSet();
        var actions = (body.Actions ?? []).Select(a => old.GetValueOrDefault(a.Id ?? "") is { } known
            ? known with { Text = Words.Text(a.Text, 1000), OwnerId = a.OwnerId, Due = a.Due, IsReminded = known.IsReminded && known.Due == a.Due }
            : new IncidentAction(Guid.NewGuid().ToString("N")[..12], Words.Text(a.Text, 1000), a.OwnerId, a.Due, null, false)).ToList();
        if (actions.Any(a => !people.Contains(a.OwnerId) && old.GetValueOrDefault(a.Id)?.OwnerId != a.OwnerId))
            throw new DomainException("action.owner", "Choose somebody who works here today.");
        i.More = body.More?.Checked() ?? i.More;
        var (cause, result) = (Words.Optional(body.Cause, 4000), Words.Optional(body.Result, 4000));
        if (body.State == IncidentState.Closed && (cause is null || result is null))
            throw new DomainException("comp.cause", "Write the cause and the result before you close it.");
        foreach (var owner in actions.Where(a => old.GetValueOrDefault(a.Id)?.OwnerId != a.OwnerId).Select(a => a.OwnerId).Distinct())
            await notifications.SendAsync(new("IncidentAction", i.Number, i.Place, Page(id)), [owner], ct);
        if (body.State == IncidentState.Closed && i.State != IncidentState.Closed)
        {
            (i.ClosedOn, i.ClosedBy) = (calendar.Today, user.DisplayName);
            if (i.ReportedById is { } reporter)
                await notifications.SendAsync(new("IncidentClosed", i.Number, i.Place, Page(id)), [reporter], ct);
        }
        else if (body.State != IncidentState.Closed)
        {
            (i.ClosedOn, i.ClosedBy) = (null, null);
        }
        (i.Kind, i.State, i.Severity, i.Hurt, i.LostDays, i.Cause, i.Result, i.Actions) = (body.Kind, body.State, body.Severity, body.Hurt, body.LostDays, cause, result, actions);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>The owner says that it is done.</summary>
    public async Task ActionDoneAsync(Guid id, string actionId, bool isDone, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"incident:{id}", ct);
        var i = await OpenAsync(id, ct);
        if (i.Actions.FirstOrDefault(a => a.Id == actionId) is not { } action || (!duties.IsOfficer && action.OwnerId != user.EmploymentId))
            throw new NotFoundException("Action");
        i.Actions = i.Actions.Select(a => a.Id == actionId ? a with { DoneOn = isDone ? calendar.Today : null } : a).ToList();
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task RunAsync(CancellationToken ct)
    {
        var today = calendar.Today;
        // Also of closed ones: what was agreed is still to be done.
        foreach (var i in (await db.Set<Incident>().ToListAsync(ct)).Where(i => i.Actions.Any(a => a.DoneOn is null && !a.IsReminded && a.Due <= today)))
        {
            foreach (var owner in i.Actions.Where(a => a.DoneOn is null && !a.IsReminded && a.Due <= today).Select(a => a.OwnerId).Distinct())
                await notifications.SendAsync(new("IncidentActionDue", i.Number, i.Place, Page(i.Id)), [owner], ct);
            i.Actions = i.Actions.Select(a => a.DoneOn is null && a.Due <= today ? a with { IsReminded = true } : a).ToList();
        }
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }
}
