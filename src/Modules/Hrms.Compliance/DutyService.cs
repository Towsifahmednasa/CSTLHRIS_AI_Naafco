using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Compliance;

public sealed record DutyDoneBody(DutyState State, DateOnly? On, string? Note);

public sealed record ReadyDutyChoice(string Key, DateOnly FirstDue, Guid OwnerId);

public sealed class DutyService(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IEmployeeDirectory employees, INotifications notifications, IAccountDirectory accounts) : IBackgroundWork
{
    public bool IsBangla => user.Language == "bn";
    public bool IsOfficer => user.IsHr() || user.IsInRole(Roles.Compliance);

    public void RequireOfficer()
    {
        if (!IsOfficer)
            throw new ForbiddenException("You do not have permission for this action.");
    }

    public Task<Dictionary<Guid, DutyData>> DutiesAsync(CancellationToken ct) => db.Set<Duty>().AsNoTracking().ToDictionaryAsync(d => d.Id, d => d.Data, ct);

    public async Task<Guid> SaveAsync(Guid? id, DutyData body, CancellationToken ct)
    {
        RequireOfficer();
        var data = body.Checked();
        if ((await employees.EveryoneAsync(ct)).All(p => p.Id != data.OwnerId))
            throw new DomainException("action.owner", "Choose somebody who works here today.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync("duties", ct);
        var duty = id is null ? new Duty(data) : await db.Set<Duty>().SingleOrDefaultAsync(d => d.Id == id, ct) ?? throw new NotFoundException("Duty");
        var old = duty.Data;
        duty.Data = data;
        if (id is null)
        {
            db.Add(duty);
        }
        else
        {
            // Days to come follow the new rule. What is done or late already stays as it was, with its owner of today.
            var today = calendar.Today;
            var open = await db.Set<DutyTask>().Where(t => t.DutyId == id && t.State == DutyState.Open).ToListAsync(ct);
            foreach (var task in open)
                task.OwnerId = data.OwnerId;
            if (data.IsRetired || (old.Frequency, old.FirstDue) != (data.Frequency, data.FirstDue))
            {
                var kept = await db.Set<ComplianceFile>().Where(f => f.Owner == FileOwner.DutyTask).Select(f => f.OwnerId).ToListAsync(ct);
                db.RemoveRange(open.Where(t => t.Due >= today && !kept.Contains(t.Id)));
            }
        }
        await db.SaveChangesAsync(ct);
        await FillAsync([duty], ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return duty.Id;
    }

    /// <summary>Takes duties from the ready list. One that is there already is left alone.</summary>
    public async Task<int> TakeAsync(IReadOnlyList<ReadyDutyChoice> choices, CancellationToken ct)
    {
        RequireOfficer();
        var known = (await DutiesAsync(ct)).Values.Select(d => d.Title).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = 0;
        foreach (var choice in choices)
        {
            var ready = ReadyDuties.Get(choice.Key);
            if (!known.Add(ready.Title))
                continue;
            await SaveAsync(null, new(ready.Title, ready.TitleBn, IsBangla ? ready.AboutBn : ready.About, ready.Area, ready.Source, ready.Frequency, choice.FirstDue, choice.OwnerId, ready.WarnDays, ready.NeedsProof), ct);
            added++;
        }
        return added;
    }

    /// <summary>Puts the days of the coming year into the calendar. The caller holds "duties" and saves.</summary>
    private async Task FillAsync(IReadOnlyCollection<Duty> duties, CancellationToken ct)
    {
        var (today, end) = (calendar.Today, calendar.Today.AddYears(1));
        var ids = duties.Select(d => d.Id).ToList();
        var known = (await db.Set<DutyTask>().Where(t => ids.Contains(t.DutyId)).Select(t => new { t.DutyId, t.Due }).ToListAsync(ct)).Select(t => (t.DutyId, t.Due)).ToHashSet();
        foreach (var duty in duties.Where(d => !d.Data.IsRetired))
            db.AddRange(duty.Data.Days(today, end).Where(day => !known.Contains((duty.Id, day))).Select(day => new DutyTask(duty.Id, day, duty.Data.OwnerId)));
    }

    /// <summary>For the owner and for those who keep the calendar.</summary>
    public async Task<DutyTask> OpenAsync(Guid id, CancellationToken ct) =>
        await db.Set<DutyTask>().SingleOrDefaultAsync(t => t.Id == id, ct) is { } task && (IsOfficer || task.OwnerId == user.EmploymentId) ? task : throw new NotFoundException("Task");

    public async Task MarkAsync(Guid id, DutyDoneBody body, CancellationToken ct)
    {
        var task = await OpenAsync(id, ct);
        if (!Enum.IsDefined(body.State) || (body.State == DutyState.NotNeeded && !IsOfficer))
            throw new ForbiddenException("Only those who keep the calendar can say that it is not needed.");
        var note = Words.Optional(body.Note, 1000);
        if (body.State == DutyState.NotNeeded && note is null)
            throw new DomainException("comp.why", "Say why it is not needed.");
        if (body.State == DutyState.Done && (body.On > calendar.Today || body.On < task.Due.AddYears(-1)))
            throw new DomainException("comp.day", "Check the day.");
        if (body.State == DutyState.Done && (await DutiesAsync(ct))[task.DutyId].NeedsProof && !await db.Set<ComplianceFile>().AnyAsync(f => f.Owner == FileOwner.DutyTask && f.OwnerId == id, ct))
            throw new DomainException("comp.proof", "Add the proof first, such as the receipt.");
        if (body.State == DutyState.Open && !IsOfficer)
            throw new ForbiddenException("Only those who keep the calendar can open it again.");
        (task.State, task.Note, task.DoneOn, task.DoneBy) = body.State == DutyState.Open ? (DutyState.Open, null, null, null) : (body.State, note, (DateOnly?)(body.On ?? calendar.Today), (string?)user.DisplayName);
        await db.SaveChangesAsync(ct);
    }

    public async Task RunAsync(CancellationToken ct)
    {
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            await db.HoldAsync("duties", ct);
            await FillAsync(await db.Set<Duty>().ToListAsync(ct), ct);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        var (today, duties) = (calendar.Today, await DutiesAsync(ct));
        var last = today.AddDays(180);
        var officers = (await accounts.FindAsync([], [Roles.Compliance, Roles.HrHead], ct)).Select(a => a.UserId).ToList();
        foreach (var task in await db.Set<DutyTask>().Where(t => t.State == DutyState.Open && ((!t.ToldSoon && t.Due <= last) || (!t.ToldLate && t.Due < today))).ToListAsync(ct))
        {
            var duty = duties[task.DutyId];
            if (!task.ToldLate && task.Due < today)
            {
                (task.ToldLate, task.ToldSoon) = (true, true);
                await notifications.SendAsync(new("DutyLate", duty.Title, "", $"/compliance/tasks/{task.Id}"), [task.OwnerId], ct);
                notifications.Send(new("DutyLate", duty.Title, "", $"/compliance/tasks/{task.Id}"), officers);
            }
            else if (!task.ToldSoon && task.Due <= today.AddDays(duty.WarnDays))
            {
                task.ToldSoon = true;
                await notifications.SendAsync(new("DutyDue", duty.Title, "", $"/compliance/tasks/{task.Id}"), [task.OwnerId], ct);
            }
        }
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }
}
