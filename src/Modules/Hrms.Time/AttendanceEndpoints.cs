using System.Globalization;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Time;

public sealed record PunchBody(double? Latitude, double? Longitude, byte[]? Photo = null);
public sealed record ImportBody(string? Text);
public sealed record RosterItem(Guid EmploymentId, DateOnly Date, Guid? ShiftId, bool IsUsual);
public sealed record RosterBody(List<RosterItem>? Items);

internal static class AttendanceEndpoints
{
    public static void MapAttendance(this RouteGroupBuilder attendance)
    {
        attendance.MapGet("/days", async (
            DateOnly month, AttendanceService service, IEmployeeDirectory employees, HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct, Guid? employmentId = null) =>
        {
            var person = await employees.GetVisibleAsync(employmentId ?? user.EmploymentId ?? default, calendar.Today, ct);
            var (from, to) = TimeModule.MonthOf(month);
            var days = (await service.DaysAsync([person], from, to, ct))[person.Id];
            return new
            {
                person.Id, person.FullName, person.EmployeeNo, Days = days, Totals = AttendanceTotals.Of(days), IsClosed = await db.Set<ClosedMonth>().AnyAsync(m => m.Month == from, ct),
            };
        });

        // The caller's own day, for the button that clocks in.
        attendance.MapGet("/today", async (AttendanceService service, IEmployeeDirectory employees, HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            var settings = await db.Set<TimeSettings>().AsNoTracking().SingleAsync(ct);
            if (user.EmploymentId is not { } me)
                return Results.Ok(new { settings.WebPunch, settings.WantsPhoto, settings.PhotoDays, Punches = Array.Empty<DateTime>(), Day = (AttendanceDay?)null });
            var person = await employees.GetVisibleAsync(me, calendar.Today, ct);
            var since = calendar.Moment(calendar.Today.ToDateTime(default));
            var punches = await db.Set<Punch>().Where(p => p.EmploymentId == me && p.At >= since).OrderBy(p => p.At).Select(p => p.At).ToListAsync(ct);
            return Results.Ok(new
            {
                settings.WebPunch, settings.WantsPhoto, settings.PhotoDays, Punches = punches.Select(calendar.Local).ToArray(), Day = (await service.DaysAsync([person], calendar.Today, calendar.Today, ct))[me].SingleOrDefault(),
            });
        });

        attendance.MapPost("/punches", async (PunchBody body, AttendanceService service, BusinessCalendar calendar, CancellationToken ct) =>
        {
            await service.PunchAsync(body.Latitude, body.Longitude, body.Photo, ct);
            return new { At = calendar.LocalNow };
        });

        // For the person, their managers and HR: whoever sees the month sees these.
        attendance.MapGet("/photos", async (DateOnly date, Guid employmentId, IEmployeeDirectory employees, HrmsDbContext db, BusinessCalendar calendar, CancellationToken ct) =>
        {
            await employees.GetVisibleAsync(employmentId, calendar.Today, ct);
            // A night shift ends on the next day.
            var (from, to) = (calendar.Moment(date.ToDateTime(default)), calendar.Moment(date.AddDays(1).ToDateTime(new(12, 0))));
            var photos = await db.Set<PunchPhoto>().Where(p => p.EmploymentId == employmentId && p.At >= from && p.At < to).OrderBy(p => p.At).Select(p => new { p.Id, p.At }).ToListAsync(ct);
            return photos.Select(p => new { p.Id, At = calendar.Local(p.At) });
        });
        attendance.MapGet("/photos/{id:guid}", async (Guid id, IEmployeeDirectory employees, HrmsDbContext db, ICurrentUser user, IAccessLog log, BusinessCalendar calendar, HttpContext http, CancellationToken ct) =>
        {
            var photo = await db.Set<PunchPhoto>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct) ?? throw new NotFoundException("Photo");
            await employees.GetVisibleAsync(photo.EmploymentId, calendar.Today, ct);
            if (photo.EmploymentId != user.EmploymentId)
            {
                await log.NoteAsync("punchPhoto", photo.Id, calendar.Local(photo.At).ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture), photo.EmploymentId, ct);
                await db.SaveChangesAsync(ct);
            }
            http.Response.Headers.CacheControl = "no-store";
            return Results.File(photo.Content, "image/jpeg");
        });

        attendance.MapGet("/summary", async (
            DateOnly month, AttendanceService service, IEmployeeDirectory employees, HrmsDbContext db, CancellationToken ct, string? search = null, int page = 1) =>
        {
            const int pageSize = 50;
            var (from, to) = TimeModule.MonthOf(month);
            var (total, people) = await employees.VisibleBetweenAsync(from, to, search, (Math.Max(page, 1) - 1) * pageSize, pageSize, ct);
            var totals = await Totals(people, from, to, service, db, ct);
            return new { Total = total, PageSize = pageSize, Items = people.Select(p => new { p.Id, p.EmployeeNo, p.FullName, p.Department, Totals = totals[p.Id] }) };
        });

        attendance.MapGet("/summary.xlsx", async (DateOnly month, AttendanceService service, IEmployeeDirectory employees, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            if (user.PositionsAs(Roles.HrAdmin, Roles.HrHead).Count == 0)
                user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            var (from, to) = TimeModule.MonthOf(month);
            var (_, people) = await employees.VisibleBetweenAsync(from, to, null, 0, int.MaxValue, ct);
            var totals = await Totals(people, from, to, service, db, ct);
            return Excel.File($"attendance-{from:yyyy-MM}",
                ["Employee no.", "Name", "Department", "Work days", "Present", "Late", "Late minutes", "Left early", "Absent", "Paid leave", "Unpaid leave", "Missing punch",
                    "Free days worked", "Worked hours", "Overtime hours", "Counted overtime hours"],
                people.Select(p => (P: p, T: totals[p.Id])).Select(x => new object?[]
                {
                    x.P.EmployeeNo, x.P.FullName, x.P.Department, x.T.WorkDays, x.T.Present, x.T.Late, x.T.LateMinutes, x.T.EarlyOut, x.T.Absent, x.T.PaidLeave, x.T.UnpaidLeave,
                    x.T.MissingPunch, x.T.FreeDaysWorked, Hours(x.T.WorkedMinutes), Hours(x.T.OvertimeMinutes), Hours(x.T.CountedOvertime),
                }));
            static decimal Hours(int minutes) => Math.Round(minutes / 60m, 2);
        });

        // The register as it hangs on the wall: a line for each person and a column for each day.
        attendance.MapGet("/register", async (DateOnly month, AttendanceService service, IEmployeeDirectory employees, CancellationToken ct, string? search = null, int page = 1) =>
        {
            const int pageSize = 50;
            var (from, to) = TimeModule.MonthOf(month);
            var (total, people) = await employees.VisibleBetweenAsync(from, to, search, (Math.Max(page, 1) - 1) * pageSize, pageSize, ct);
            var days = await service.DaysAsync(people, from, to, ct);
            return new { Total = total, PageSize = pageSize, Items = people.Select(p => new { p.Id, p.EmployeeNo, p.FullName, p.Department, Days = days[p.Id].Select(d => new { d.Date, Code = RegisterCode(d) }) }) };
        });
        attendance.MapGet("/register.xlsx", async (DateOnly month, AttendanceService service, IEmployeeDirectory employees, ICurrentUser user, CancellationToken ct) =>
        {
            if (user.PositionsAs(Roles.HrAdmin, Roles.HrHead).Count == 0)
                user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            var (from, to) = TimeModule.MonthOf(month);
            var (_, people) = await employees.VisibleBetweenAsync(from, to, null, 0, int.MaxValue, ct);
            var days = await service.DaysAsync(people, from, to, ct);
            var dates = Enumerable.Range(0, to.DayNumber - from.DayNumber + 1).Select(from.AddDays).ToList();
            return Excel.File($"register-{from:yyyy-MM}", ["Employee no.", "Name", "Department", .. dates.Select(d => d.Day.ToString(CultureInfo.InvariantCulture)), "Present", "Leave", "Absent"],
                people.Select(p => (Person: p, Codes: days[p.Id].ToDictionary(d => d.Date, RegisterCode))).Select(x => (object?[])
                [
                    x.Person.EmployeeNo, x.Person.FullName, x.Person.Department, .. dates.Select(d => x.Codes.GetValueOrDefault(d)),
                    x.Codes.Values.Count(c => c is "P" or "L" or "M"), x.Codes.Values.Count(c => c == "V"), x.Codes.Values.Count(c => c == "A"),
                ]));
        });

        // One day of everybody the caller may see: who is here, who is not, and what is wrong.
        attendance.MapGet("/board", async (DateOnly date, AttendanceService service, IEmployeeDirectory employees, HrmsDbContext db, CancellationToken ct) =>
        {
            var (_, people) = await employees.VisibleAsync(date, null, 0, int.MaxValue, ct);
            var days = await service.DaysAsync(people, date, date, ct);
            var rows = people.Select(p => (Person: p, Day: days[p.Id].SingleOrDefault())).Where(r => r.Day is not null).ToList();
            return new
            {
                IsStarted = await db.Set<TimeSettings>().AnyAsync(s => s.StartsOn <= date, ct),
                Counts = rows.GroupBy(r => r.Day!.Status).Select(g => new { Status = g.Key, Count = g.Count() }), Late = rows.Count(r => r.Day!.LateMinutes > 0),
                Items = rows.Where(r => r.Day!.Status is not (DayStatus.WeeklyOff or DayStatus.Holiday) || r.Day.In is not null)
                    .Select(r => new { r.Person.Id, r.Person.EmployeeNo, r.Person.FullName, r.Person.Department, r.Day }),
            };
        });

        // What needs somebody's attention, over a stretch of days.
        attendance.MapGet("/exceptions", async (DateOnly from, DateOnly to, AttendanceService service, IEmployeeDirectory employees, CancellationToken ct) =>
        {
            if (to.DayNumber - from.DayNumber is < 0 or > 31)
                throw new DomainException("time.range", "Choose up to 31 days.");
            var (_, people) = await employees.VisibleBetweenAsync(from, to, null, 0, int.MaxValue, ct);
            var days = await service.DaysAsync(people, from, to, ct);
            var rows = people.SelectMany(p => days[p.Id].Where(IsException).Select(d => new { p.Id, p.EmployeeNo, p.FullName, p.Department, Day = d })).ToList();
            return new
            {
                Total = rows.Count, Items = rows.OrderByDescending(r => r.Day.Date).ThenBy(r => r.EmployeeNo).Take(500),
                // Who is late or absent again and again.
                Often = rows.Where(r => r.Day.Status == DayStatus.Absent || r.Day.LateMinutes > 0).GroupBy(r => new { r.Id, r.FullName })
                    .Select(g => new { g.Key.Id, g.Key.FullName, Late = g.Count(r => r.Day.LateMinutes > 0), Absent = g.Count(r => r.Day.Status == DayStatus.Absent) })
                    .Where(g => g.Late + g.Absent >= 3).OrderByDescending(g => g.Late + g.Absent).Take(20),
            };
        });

        attendance.MapPost("/imports", async (ImportBody body, AttendanceService service, CancellationToken ct) =>
        {
            var result = await service.ImportAsync(body.Text ?? "", ct);
            return new { result.Added, result.Repeated, ProblemCount = result.Problems.Count, Problems = result.Problems.Take(100) };
        });

        attendance.MapPost("/corrections", async (CorrectionBody body, AttendanceService service, CancellationToken ct) => Results.Accepted(value: new { RequestId = await service.CorrectAsync(body, ct) }));
        attendance.MapPut("/corrections/{requestId:guid}", async (Guid requestId, CorrectionBody body, AttendanceService service, CancellationToken ct) =>
        {
            await service.ReCorrectAsync(requestId, body, ct);
            return new { RequestId = requestId };
        });

        attendance.MapPost("/overtime", async (OvertimeBody body, AttendanceService service, CancellationToken ct) => Results.Accepted(value: new { RequestId = await service.ClaimAsync(body, ct) }));
        attendance.MapPut("/overtime/{requestId:guid}", async (Guid requestId, OvertimeBody body, AttendanceService service, CancellationToken ct) =>
        {
            await service.ReClaimAsync(requestId, body, ct);
            return new { RequestId = requestId };
        });

        attendance.MapGet("/months/{month}", (DateOnly month, TimesheetService service, CancellationToken ct) => service.StateAsync(month, ct));
        attendance.MapPost("/months/{month}/close", async (DateOnly month, TimesheetService service, CancellationToken ct) => new { People = await service.CloseAsync(month, ct) });
        attendance.MapPost("/months/{month}/open", async (DateOnly month, TimesheetService service, CancellationToken ct) =>
        {
            await service.ReopenAsync(month, ct);
            return new { Month = month };
        });

        MapRoster(attendance);
    }

    private static bool IsException(AttendanceDay d) => d.Status is DayStatus.Absent or DayStatus.MissingPunch || d.LateMinutes > 0 || d.EarlyMinutes > 0;

    /// <summary>A closed month shows what was written down when it was closed.</summary>
    /// <summary>One letter for a day: present, late, missing punch, half a day of leave, leave (V), absent, holiday, weekly day off. Nothing for a day that has not been.</summary>
    private static string? RegisterCode(AttendanceDay d) => d.Status switch
    {
        DayStatus.Present or DayStatus.Working => d.Leave is > 0 and < 1 ? "½" : d.LateMinutes > 0 ? "L" : "P",
        DayStatus.MissingPunch => "M", DayStatus.OnLeave => "V", DayStatus.Absent => "A",
        DayStatus.Holiday => d.In is null ? "H" : "P", DayStatus.WeeklyOff => d.In is null ? "W" : "P",
        _ => null,
    };

    private static async Task<IReadOnlyDictionary<Guid, AttendanceTotals>> Totals(
        IReadOnlyList<EmployeeInfo> people, DateOnly from, DateOnly to, AttendanceService service, HrmsDbContext db, CancellationToken ct)
    {
        if (await db.Set<ClosedMonth>().AnyAsync(m => m.Month == from, ct))
        {
            var ids = people.Select(p => p.Id).ToList();
            var sheets = await db.Set<Timesheet>().AsNoTracking().Where(t => t.Month == from && ids.Contains(t.EmploymentId)).ToDictionaryAsync(t => t.EmploymentId, t => t.Totals, ct);
            return people.ToDictionary(p => p.Id, p => sheets.GetValueOrDefault(p.Id) ?? AttendanceTotals.Of([]));
        }
        return (await service.DaysAsync(people, from, to, ct)).ToDictionary(p => p.Key, p => AttendanceTotals.Of(p.Value));
    }

    private static void MapRoster(RouteGroupBuilder attendance)
    {
        attendance.MapSwaps();
        attendance.MapGet("/roster", async (DateOnly from, DateOnly to, HrmsDbContext db, IEmployeeDirectory employees, ICurrentUser user, CancellationToken ct, string? search = null, int page = 1) =>
        {
            const int pageSize = 50;
            if (to.DayNumber - from.DayNumber is < 0 or > 31)
                throw new DomainException("time.range", "Choose up to 31 days.");
            var (total, people) = await employees.VisibleBetweenAsync(from, to, search, (Math.Max(page, 1) - 1) * pageSize, pageSize, ct);
            var ids = people.Select(p => p.Id).ToList();
            var settings = await db.Set<TimeSettings>().AsNoTracking().SingleAsync(ct);
            var planned = (await db.Set<RosterDay>().AsNoTracking().Where(r => ids.Contains(r.EmploymentId) && r.Date >= from && r.Date <= to).ToListAsync(ct)).ToDictionary(r => (r.EmploymentId, r.Date));
            var usual = (await db.Set<ShiftAssignment>().AsNoTracking().Where(a => ids.Contains(a.EmploymentId) && a.From <= to).ToListAsync(ct)).ToLookup(a => a.EmploymentId);
            var away = (await db.Set<LeaveRequest>().Where(r => ids.Contains(r.EmploymentId) && r.State == LeaveState.Approved && r.From <= to && r.To >= from)
                .Select(r => new { r.EmploymentId, r.From, r.To }).ToListAsync(ct)).ToLookup(r => r.EmploymentId);
            var dates = Enumerable.Range(0, to.DayNumber - from.DayNumber + 1).Select(from.AddDays).ToList();
            return new
            {
                Total = total, PageSize = pageSize,
                Items = people.Select(p => new
                {
                    p.Id, p.EmployeeNo, p.FullName, CanEdit = p.Id != user.EmploymentId,
                    Days = dates.Select(d => new
                    {
                        Date = d, IsUsual = !planned.ContainsKey((p.Id, d)), IsAway = away[p.Id].Any(a => a.From <= d && a.To >= d),
                        ShiftId = planned.TryGetValue((p.Id, d), out var day) ? day.ShiftId : settings.WeeklyOff.Contains(d.DayOfWeek) ? null
                            : usual[p.Id].Where(a => a.From <= d).OrderByDescending(a => a.From).FirstOrDefault()?.ShiftId ?? settings.DefaultShiftId,
                    }),
                }),
            };
        });

        // For HR, and for managers about their own team.
        attendance.MapPut("/roster", async (RosterBody body, HrmsDbContext db, IEmployeeDirectory employees, ICurrentUser user, Months months, BusinessCalendar calendar, CancellationToken ct) =>
        {
            if (body.Items is not { Count: > 0 and <= 5000 } items || items.Select(i => (i.EmploymentId, i.Date)).Distinct().Count() != items.Count)
                throw new DomainException("time.range", "Choose up to 31 days.");
            var ids = items.Select(i => i.EmploymentId).Distinct().ToList();
            if (ids.Contains(user.EmploymentId ?? default))
                throw new ForbiddenException("Somebody else plans your own days.");
            var hr = await employees.HrScopeAsync(ct, true);
            if (ids.Where(id => !hr.Has(id)).Except(user.EmploymentId is { } me ? await employees.TeamAsync(me, ct) : []).Any())
                throw new ForbiddenException("You can plan only your own team.");
            var shifts = items.Select(i => i.ShiftId).OfType<Guid>().Distinct().ToList();
            if (await db.Set<Shift>().CountAsync(s => shifts.Contains(s.Id), ct) != shifts.Count || (await employees.NamesAsync(ids, ct)).Count != ids.Count)
                throw new NotFoundException("Shift");
            var (from, to) = (items.Min(i => i.Date), items.Max(i => i.Date));
            if (from < calendar.Today.AddYears(-1) || to > calendar.Today.AddYears(1))
                throw new DomainException("time.range", "Choose up to 31 days.");
            await months.RequireOpenAsync(from, to, ct);
            var have = (await db.Set<RosterDay>().Where(r => ids.Contains(r.EmploymentId) && r.Date >= from && r.Date <= to).ToListAsync(ct)).ToDictionary(r => (r.EmploymentId, r.Date));
            foreach (var item in items)
            {
                var old = have.GetValueOrDefault((item.EmploymentId, item.Date));
                if (item.IsUsual)
                {
                    if (old is not null)
                        db.Remove(old);
                }
                else if (old is null)
                    db.Add(new RosterDay(item.EmploymentId, item.Date, item.ShiftId));
                else
                    old.ShiftId = item.ShiftId;
            }
            await db.SaveChangesAsync(ct);
            return new { Saved = items.Count };
        });
    }
}
