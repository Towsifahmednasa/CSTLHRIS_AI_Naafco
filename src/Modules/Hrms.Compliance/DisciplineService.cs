using System.Text.Json;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Compliance;

public sealed record RaiseBody(Guid EmploymentId, string Text);
public sealed record NoticeBody(string Text, DateOnly? AnswerBy);
public sealed record TextBody(string? Text);
public sealed record HearingBody(DateTime? At, string? Place, string? Notes);
public sealed record ProposalBody(DisciplineOutcome Outcome, string Reason);
public sealed record AppealAnswerBody(DisciplineOutcome Outcome, string Text);

/// <summary>What the approver sees.</summary>
public sealed record DisciplinePayload(string Number, string Notice, DateOnly? NoticedOn, string? Answer, DateTime? HearingAt, string? HearingNotes, string Outcome, string Reason, int EarlierWarnings);

/// <summary>Only the head of HR and the case handlers read these. The assistant never does.</summary>
public sealed class DisciplineService(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IEmployeeDirectory employees, IWorkflowService workflow, INotifications notifications, IAccountDirectory accounts)
    : IApprovedChangeHandler, IBackgroundWork
{
    public const string DecisionType = "discipline.decision";

    public bool Handles(string transactionType) => transactionType == DecisionType;
    public bool IsConfidential(string transactionType) => true;
    public IReadOnlyList<WorkflowFact> Facts(string transactionType) => [new("outcome", false), new("earlierWarnings", true)];

    public bool IsHandler => user.IsInRole(Roles.HrHead) || user.IsInRole(Roles.Cases);
    private static string Page(Guid id) => $"/compliance/cases/{id}";

    public async Task<ComplianceSettingsData> SettingsAsync(CancellationToken ct) => (await db.Set<ComplianceSettings>().AsNoTracking().SingleAsync(ct)).Data;

    /// <summary>By a handler about anybody, by a manager about the own team.</summary>
    public async Task<(Guid Id, string Number)> RaiseAsync(RaiseBody body, CancellationToken ct)
    {
        if (body.EmploymentId == user.EmploymentId)
            throw new ForbiddenException("Nobody raises a case against themselves.");
        if (!IsHandler && !(user.EmploymentId is { } me && (await employees.TeamAsync(me, ct)).Contains(body.EmploymentId)))
            throw new NotFoundException("Employee");
        if (!(await employees.NamesAsync([body.EmploymentId], ct)).ContainsKey(body.EmploymentId))
            throw new NotFoundException("Employee");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync("discipline-number", ct);
        var prefix = $"D-{calendar.Today.Year}-";
        var last = await db.Set<Discipline>().Where(d => d.Number.StartsWith(prefix)).OrderByDescending(d => d.Number.Length).ThenByDescending(d => d.Number).Select(d => d.Number).FirstOrDefaultAsync(ct);
        var c = new Discipline($"{prefix}{(last is null ? 0 : int.Parse(last[prefix.Length..])) + 1:0000}", body.EmploymentId, Words.Text(body.Text, 8000), calendar.Today, user.DisplayName, user.UserId);
        db.Add(c);
        await TellHandlersAsync("DisciplineNew", c, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (c.Id, c.Number);
    }

    /// <summary>The case and whether the caller is the employee concerned, who sees it from the notice on.</summary>
    public async Task<(Discipline Case, bool IsMine)> OpenAsync(Guid id, CancellationToken ct)
    {
        var c = await db.Set<Discipline>().SingleOrDefaultAsync(d => d.Id == id, ct);
        if (c is not null && c.EmploymentId == user.EmploymentId)
            return c.IsKnown ? (c, true) : throw new NotFoundException("Case");
        return c is not null && IsHandler ? (c, false) : throw new NotFoundException("Case");
    }

    public Task DropAsync(Guid id, TextBody body, CancellationToken ct) => HandleAsync(id, [DisciplineState.Raised, DisciplineState.Noticed, DisciplineState.Answered], async c =>
    {
        (c.State, c.Reason) = (DisciplineState.Dropped, Words.Text(body.Text, 4000));
        if (c.IsKnown)
            await TellEmployeeAsync("DisciplineDropped", c, ct);
    }, ct);

    /// <summary>Tells the employee what they are said to have done, and asks for their side.</summary>
    public Task NoticeAsync(Guid id, NoticeBody body, CancellationToken ct) => HandleAsync(id, [DisciplineState.Raised], async c =>
    {
        var by = body.AnswerBy ?? calendar.Today.AddDays((await SettingsAsync(ct)).AnswerDays);
        if (by <= calendar.Today || by > calendar.Today.AddMonths(6))
            throw new DomainException("comp.day", "Check the day.");
        (c.State, c.Notice, c.NoticedOn, c.AnswerBy) = (DisciplineState.Noticed, Words.Text(body.Text, 8000), calendar.Today, by);
        await TellEmployeeAsync("DisciplineNotice", c, ct);
    }, ct);

    public Task AnswerAsync(Guid id, TextBody body, CancellationToken ct) => MineAsync(id, async c =>
    {
        if (c.State != DisciplineState.Noticed)
            throw new ConflictException("No answer is expected now.");
        (c.State, c.Answer, c.AnsweredOn) = (DisciplineState.Answered, Words.Text(body.Text, 8000), calendar.Today);
        await TellHandlersAsync("DisciplineAnswer", c, ct);
    }, ct);

    public Task HearingAsync(Guid id, HearingBody body, CancellationToken ct) => HandleAsync(id, [DisciplineState.Noticed, DisciplineState.Answered], async c =>
    {
        var place = Words.Optional(body.Place);
        if (body.At is { } at && (at, place) != (c.HearingAt, c.HearingPlace))
        {
            if (at < c.NoticedOn!.Value.ToDateTime(default) || at > calendar.LocalNow.AddYears(1) || place is null)
                throw new DomainException("comp.hearing", "Enter the day, the hour and the place.");
            if (at > calendar.LocalNow)
                await TellEmployeeAsync("DisciplineHearing", c, ct);
        }
        (c.HearingAt, c.HearingPlace, c.HearingNotes) = (body.At, place, Words.Optional(body.Notes, 8000));
    }, ct);

    /// <summary>The employee was heard, or had the time to answer. The decision is approved by somebody else.</summary>
    public Task ProposeAsync(Guid id, ProposalBody body, CancellationToken ct) => HandleAsync(id, [DisciplineState.Noticed, DisciplineState.Answered, DisciplineState.Proposed], async c =>
    {
        if (!Enum.IsDefined(body.Outcome))
            throw new DomainException("comp.outcome", "Choose the outcome.");
        if (c.State == DisciplineState.Noticed && c.AnswerBy >= calendar.Today)
            throw new DomainException("comp.not_heard", "The employee can still answer. Decide after the last day.");
        var today = calendar.Today;
        var earlier = await db.Set<Discipline>().CountAsync(d => d.EmploymentId == c.EmploymentId && d.Id != id && d.CountsUntil >= today, ct);
        (c.Outcome, c.Reason, c.ProposedByUserId) = (body.Outcome, Words.Text(body.Reason, 4000), user.UserId);
        var person = (await employees.NamesAsync([c.EmploymentId], ct)).GetValueOrDefault(c.EmploymentId) ?? "";
        var payload = new DisciplinePayload(c.Number, c.Notice!, c.NoticedOn, c.Answer, c.HearingAt, c.HearingNotes, body.Outcome.ToString(), c.Reason, earlier);
        var submission = new WorkflowSubmission(DecisionType, person, c.Id, c.EmploymentId, JsonSerializer.Serialize(payload, JsonSerializerOptions.Web), null, null,
            Facts: new Dictionary<string, string> { ["outcome"] = body.Outcome.ToString(), ["earlierWarnings"] = earlier.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        if (c.State == DisciplineState.Proposed)
            await workflow.ResubmitAsync(c.RequestId!.Value, submission, ct);
        else
            c.RequestId = await workflow.SubmitAsync(submission, ct);
        c.State = DisciplineState.Proposed;
    }, ct);

    public async Task ApplyAsync(WorkflowRequestInfo request, CancellationToken ct)
    {
        var c = await db.Set<Discipline>().SingleAsync(d => d.Id == request.SubjectId, ct);
        var settings = await SettingsAsync(ct);
        (c.State, c.DecidedOn, c.AppealBy) = (DisciplineState.Decided, calendar.Today, calendar.Today.AddDays(settings.AppealDays));
        Count(c, settings);
        await TellEmployeeAsync("DisciplineDecided", c, ct);
    }

    public async Task WithdrawnAsync(WorkflowRequestInfo request, CancellationToken ct)
    {
        var c = await db.Set<Discipline>().SingleAsync(d => d.Id == request.SubjectId, ct);
        (c.State, c.Outcome, c.Reason, c.RequestId) = (c.Answer is null ? DisciplineState.Noticed : DisciplineState.Answered, null, null, null);
    }

    public Task AppealAsync(Guid id, TextBody body, CancellationToken ct) => MineAsync(id, async c =>
    {
        if (c.State != DisciplineState.Decided || c.AppealBy < calendar.Today || c.Outcome == DisciplineOutcome.NoAction)
            throw new ConflictException("The time to object is over.");
        (c.State, c.Appeal) = (DisciplineState.Appealed, Words.Text(body.Text, 8000));
        await TellHandlersAsync("DisciplineAppeal", c, ct);
    }, ct);

    /// <summary>By the head of HR or a handler who did not propose the decision. It can stay or become milder, never harder.</summary>
    public Task AnswerAppealAsync(Guid id, AppealAnswerBody body, CancellationToken ct) => HandleAsync(id, [DisciplineState.Appealed], async c =>
    {
        if (c.ProposedByUserId == user.UserId)
            throw new ForbiddenException("Somebody who did not propose the decision has to look at the objection.");
        if (!Enum.IsDefined(body.Outcome) || body.Outcome > c.Outcome)
            throw new DomainException("comp.milder", "After an objection the outcome can stay or become milder.");
        (c.State, c.Outcome, c.AppealAnswer, c.AppealDecidedBy) = (DisciplineState.Final, body.Outcome, Words.Text(body.Text, 4000), user.DisplayName);
        Count(c, await SettingsAsync(ct));
        await TellEmployeeAsync("DisciplineFinal", c, ct);
    }, ct);

    private static void Count(Discipline c, ComplianceSettingsData settings) => c.CountsUntil = c.Outcome == DisciplineOutcome.NoAction ? null : c.DecidedOn!.Value.AddMonths(settings.WarningMonths);

    public async Task RunAsync(CancellationToken ct)
    {
        var today = calendar.Today;
        foreach (var c in await db.Set<Discipline>().Where(d => (d.State == DisciplineState.Noticed && d.AnswerBy < today && !d.ToldAnswerLate) || (d.State == DisciplineState.Decided && d.AppealBy < today)).ToListAsync(ct))
        {
            if (c.State == DisciplineState.Decided)
            {
                c.State = DisciplineState.Final;
                continue;
            }
            c.ToldAnswerLate = true;
            await TellHandlersAsync("DisciplineNoAnswer", c, ct);
        }
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }

    // The news name the number only: somebody may look over the shoulder.
    private Task TellEmployeeAsync(string kind, Discipline c, CancellationToken ct) => notifications.SendAsync(new(kind, c.Number, "", Page(c.Id)), [c.EmploymentId], ct);

    private async Task TellHandlersAsync(string kind, Discipline c, CancellationToken ct) =>
        notifications.Send(new(kind, c.Number, "", Page(c.Id)), (await accounts.FindAsync([], [Roles.HrHead, Roles.Cases], ct)).Where(a => a.EmploymentId != c.EmploymentId && a.UserId != user.UserId).Select(a => a.UserId).ToList());

    private Task HandleAsync(Guid id, DisciplineState[] states, Func<Discipline, Task> change, CancellationToken ct) => ChangeAsync(id, async (c, isMine) =>
    {
        if (isMine)
            throw new ForbiddenException("Somebody else handles a case about you.");
        if (!states.Contains(c.State))
            throw new ConflictException("The case is at another step now.");
        await change(c);
    }, ct);

    private Task MineAsync(Guid id, Func<Discipline, Task> change, CancellationToken ct) => ChangeAsync(id, async (c, isMine) =>
    {
        if (!isMine)
            throw new ForbiddenException("Only the employee concerned can do this.");
        await change(c);
    }, ct);

    private async Task ChangeAsync(Guid id, Func<Discipline, bool, Task> change, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"discipline:{id}", ct);
        var (c, isMine) = await OpenAsync(id, ct);
        await change(c, isMine);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
