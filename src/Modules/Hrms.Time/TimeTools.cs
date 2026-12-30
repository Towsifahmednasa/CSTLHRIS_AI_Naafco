using System.ComponentModel;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Time;

/// <summary>What the assistant may read about leave and attendance. Never why somebody is on leave. It can fill in a leave form, but not send it.</summary>
internal sealed class TimeTools(
    HrmsDbContext db, LeaveService leave, AttendanceService attendance, IEmployeeDirectory employees, ICurrentUser user, BusinessCalendar calendar) : IAssistantTools
{
    private const string Who = "Exact employee number. Empty for the person asking.";

    private readonly List<AssistantForm> _forms = [];

    public IReadOnlyList<AssistantForm> Forms => _forms;

    public IEnumerable<AssistantTool> Tools =>
    [
        new("get_leave_balances", "How many days of each leave an employee was given, has taken, has asked for and has left, in one year. Also gives the code of each leave.", Balances),
        new("prepare_leave_request", "Checks a leave of the person asking against the rules, and fills in the form for them. It does not send anything.", Prepare),
        new("get_leave_calendar", "Who of the people this person may see is on approved leave in a period. Up to 31 days.", Calendar),
        new("get_attendance", "One employee's attendance day by day in one month, with totals.", Attendance),
        new("get_attendance_exceptions", "Who was late, absent, left early or has a missing punch in a period, among the people this person may see. Up to 31 days.", Exceptions),
    ];

    private async Task<object> Balances([Description(Who)] string? employeeNo = null, [Description("Empty for this year.")] int? year = null, CancellationToken ct = default)
    {
        var person = await Find(employeeNo, ct);
        return new { person.FullName, Year = year ?? calendar.Today.Year, Leave = await leave.BalancesAsync(person.Id, year ?? calendar.Today.Year, ct) };
    }

    private async Task<object> Prepare(
        [Description("The code of the leave, from get_leave_balances.")] string leaveCode, [Description("yyyy-MM-dd")] string firstDay, [Description("yyyy-MM-dd")] string lastDay,
        [Description("Only for half of a single day.")] bool isHalfDay = false, [Description("In the person's own words. Empty when they gave none.")] string? reason = null, CancellationToken ct = default)
    {
        if (user.EmploymentId is null)
            throw new DomainException("time.no_employee", "This account is not linked to an employee.");
        var (from, to) = (Day(firstDay), Day(lastDay));
        var type = await db.Set<LeaveType>().AsNoTracking().SingleOrDefaultAsync(t => t.Code == leaveCode, ct) ?? throw new NotFoundException("Leave type");
        var preview = await leave.PreviewAsync(new(null, type.Id, from, to, isHalfDay, reason), default, ct);
        _forms.Clear(); // the newest wish counts
        _forms.Add(new("leave", $"/leave?type={type.Id}&from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}{(isHalfDay ? "&half=1" : "")}"
            + (string.IsNullOrWhiteSpace(reason) ? "" : "&reason=" + Uri.EscapeDataString(reason.Length > 500 ? reason[..500] : reason))));
        return new { Result = "The rules allow it. The form is filled in and shown below the answer. Nothing was sent: the person must open it and send it.", Leave = leave.Name(type), preview };
    }

    private async Task<object> Calendar([Description("yyyy-MM-dd")] string firstDay, [Description("yyyy-MM-dd")] string lastDay, CancellationToken ct = default)
    {
        var (from, to) = Period(firstDay, lastDay);
        var names = (await employees.VisibleBetweenAsync(from, to, null, 0, int.MaxValue, ct)).Items.ToDictionary(p => p.Id, p => p.FullName);
        var ids = names.Keys.ToList();
        return (await db.Set<LeaveRequest>().Where(r => ids.Contains(r.EmploymentId) && r.State == LeaveState.Approved && r.From <= to && r.To >= from)
            .OrderBy(r => r.From).Take(200).Select(r => new { r.EmploymentId, r.From, r.To, r.IsHalfDay }).ToListAsync(ct))
            .Select(r => new { Name = names[r.EmploymentId], r.From, r.To, r.IsHalfDay });
    }

    private async Task<object> Attendance([Description(Who)] string? employeeNo = null, [Description("As yyyy-MM. Empty for this month.")] string? month = null, CancellationToken ct = default)
    {
        var person = await Find(employeeNo, ct);
        var (from, to) = TimeModule.MonthOf(string.IsNullOrWhiteSpace(month) ? calendar.Today : Day(month + "-01"));
        var days = (await attendance.DaysAsync([person], from, to, ct))[person.Id];
        return new { person.FullName, Totals = AttendanceTotals.Of(days), Days = days.Where(d => d.Status != DayStatus.Upcoming).Select(Row) };
    }

    private async Task<object> Exceptions([Description("yyyy-MM-dd")] string firstDay, [Description("yyyy-MM-dd")] string lastDay, CancellationToken ct = default)
    {
        var (from, to) = Period(firstDay, lastDay);
        var (_, people) = await employees.VisibleBetweenAsync(from, to, null, 0, int.MaxValue, ct);
        var days = await attendance.DaysAsync(people, from, to, ct);
        return people.Select(p => new
        {
            p.FullName, p.EmployeeNo, Late = days[p.Id].Count(d => d.LateMinutes > 0), LateMinutes = days[p.Id].Sum(d => d.LateMinutes), LeftEarly = days[p.Id].Count(d => d.EarlyMinutes > 0),
            Absent = days[p.Id].Count(d => d.Status == DayStatus.Absent), MissingPunch = days[p.Id].Count(d => d.Status == DayStatus.MissingPunch),
        }).Where(r => r.Late + r.LeftEarly + r.Absent + r.MissingPunch > 0).OrderByDescending(r => r.Late + r.LeftEarly + r.Absent + r.MissingPunch).Take(50);
    }

    /// <summary>For colleagues without the kind of leave, which can be private.</summary>
    private static object Row(AttendanceDay d) => new { d.Date, d.Status, d.Shift, d.In, d.Out, d.WorkedMinutes, d.LateMinutes, d.EarlyMinutes, d.OvertimeMinutes, d.CountedOvertime };

    private static DateOnly Day(string text) => DateOnly.TryParseExact(text, "yyyy-MM-dd", out var day) ? day : throw new ArgumentException("A date must be yyyy-MM-dd.");

    private static (DateOnly, DateOnly) Period(string first, string last) => (Day(first), Day(last)) is var (from, to) && to.DayNumber - from.DayNumber is >= 0 and <= 31
        ? (from, to) : throw new DomainException("time.range", "Choose up to 31 days.");

    private async Task<EmployeeInfo> Find(string? employeeNo, CancellationToken ct)
    {
        var id = string.IsNullOrWhiteSpace(employeeNo) ? user.EmploymentId ?? default : (await employees.IdsByNumberAsync([employeeNo], ct)).GetValueOrDefault(employeeNo);
        return await employees.GetVisibleAsync(id, calendar.Today, ct);
    }
}
