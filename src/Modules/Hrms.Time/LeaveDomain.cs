using System.Text.Json.Serialization;
using Hrms.Platform;

namespace Hrms.Time;

public enum Accrual
{
    /// <summary>All days on the first day of the year.</summary>
    Yearly,

    /// <summary>A twelfth on the first day of each month.</summary>
    Monthly,
}

/// <param name="DaysPerYear">Null when there is no limit, such as leave without pay.</param>
/// <param name="CarryForwardLimit">How many unused days may move to the next year.</param>
/// <param name="CountsEveryDay">Whether weekends and holidays inside the leave use up days too, such as maternity leave.</param>
/// <param name="AfterMonths">Months of service before the first use.</param>
/// <param name="MaxAtOnce">The longest single leave, in days.</param>
/// <param name="NoticeDays">How early somebody must ask.</param>
/// <param name="DocumentAfterDays">A longer leave needs a document, such as a medical certificate.</param>
/// <param name="EncashLimit">How many unused days a year may be paid out. 0 when that is not possible.</param>
/// <param name="OnlyThroughHr">HR enters it for the employee, so that others do not even see it offered.</param>
public sealed record LeaveTypeRules(
    string Name, string? NameBn, decimal? DaysPerYear, decimal CarryForwardLimit, bool IsPaid, bool CountsEveryDay, bool AllowsHalfDay,
    Accrual Accrual = Accrual.Yearly, int AfterMonths = 0, int? MaxAtOnce = null, int NoticeDays = 0, int? DocumentAfterDays = null, decimal EncashLimit = 0,
    bool OnlyThroughHr = false, bool IsActive = true);

public sealed class LeaveType : TenantEntity
{
    private LeaveType() { }

    public LeaveType(string code, LeaveTypeRules rules)
    {
        Code = code;
        Set(rules);
    }

    public string Code { get; private set; } = "";

    /// <summary>A change counts from now on. Days already given stay as they were given.</summary>
    public LeaveTypeRules Rules { get; private set; } = null!;

    public bool IsLimited => Rules.DaysPerYear is not null;

    public void Set(LeaveTypeRules r)
    {
        if (r.DaysPerYear is < 0 or > 366 || r.CarryForwardLimit is < 0 or > 366 || r.EncashLimit is < 0 or > 366 || r.AfterMonths is < 0 or > 120
            || r.MaxAtOnce is < 1 or > 366 || r.NoticeDays is < 0 or > 366 || r.DocumentAfterDays is < 0 or > 366 || !Enum.IsDefined(r.Accrual)
            || (r.DaysPerYear is null && (r.EncashLimit > 0 || r.CarryForwardLimit > 0)))
            throw new DomainException("leave.type_days", "The days must be between 0 and 366, and leave without a limit can be neither carried over nor paid out.");
        Rules = r;
    }

    /// <summary>What somebody has earned of a year by this day, to the nearest half day for a yearly grant and to the cent of a day for a monthly one.</summary>
    public decimal EarnedBy(DateOnly today, int year, DateOnly hireDate)
    {
        var (first, last) = (new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
        if (Rules.DaysPerYear is not { } days || hireDate > last)
            return 0;
        if (Rules.Accrual == Accrual.Yearly)
        {
            var share = hireDate <= first ? 1 : (last.DayNumber - hireDate.DayNumber + 1) / (decimal)last.DayOfYear;
            return Math.Round(days * share * 2, MidpointRounding.AwayFromZero) / 2;
        }
        // The month of joining counts when it began on or after the first half.
        var begin = hireDate <= first ? 1 : hireDate.Day <= 15 ? hireDate.Month : hireDate.Month + 1;
        var months = today < first ? 0 : (today > last ? 12 : today.Month) - begin + 1;
        return months <= 0 ? 0 : Math.Round(days * months / 12, 2);
    }
}

public enum LeaveEntryKind { Entitlement, CarryForward, Adjustment, Taken, GivenBack, Encashed }

/// <summary>A line in the leave account. The balance is the sum of the lines; no line is ever changed.</summary>
public sealed class LeaveEntry(
    Guid employmentId, Guid leaveTypeId, int year, LeaveEntryKind kind, decimal days, DateTimeOffset at, Guid? leaveRequestId = null, string? note = null) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    public Guid LeaveTypeId { get; private set; } = leaveTypeId;
    public int Year { get; private set; } = year;
    public LeaveEntryKind Kind { get; private set; } = kind;
    public decimal Days { get; private set; } = days;
    public DateTimeOffset At { get; private set; } = at;
    public Guid? LeaveRequestId { get; private set; } = leaveRequestId;
    public string? Note { get; private set; } = note;
}

/// <summary>Whether it was returned or rejected is known by its workflow request.</summary>
public enum LeaveState { Submitted, Approved, Cancelled }

[JsonConverter(typeof(JsonStringEnumConverter<DayHalf>))]
public enum DayHalf { First, Second }

/// <summary>How the work goes on, and how the person is reached.</summary>
/// <param name="Half">Which half of the day, when it is only half a day.</param>
public sealed record LeaveMore(DayHalf? Half = null, Guid? StandInId = null, string? Phone = null, string? Address = null, string? HandOver = null)
{
    public LeaveMore Checked(bool isHalfDay) =>
        new(isHalfDay ? Half : null, StandInId, Words.Optional(Phone, 50), Words.Optional(Address, 500), Words.Optional(HandOver, 1000));
}

public sealed class LeaveRequest(Guid employmentId) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    public Guid LeaveTypeId { get; private set; }
    public DateOnly From { get; private set; }
    public DateOnly To { get; private set; }
    public bool IsHalfDay { get; private set; }
    public decimal Days { get; private set; }

    [Sensitive] public string Reason { get; private set; } = "";
    public Guid? DocumentId { get; private set; }
    [Sensitive] public LeaveMore More { get; private set; } = new();
    public LeaveState State { get; private set; }
    public Guid RequestId { get; internal set; }

    /// <summary>The first day back at work, once somebody has confirmed it.</summary>
    public DateOnly? ReturnedOn { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    internal void Set(LeaveBody body, decimal days) => (LeaveTypeId, From, To, IsHalfDay, Days, Reason, DocumentId, More) =
        (body.LeaveTypeId, body.From, body.To, body.IsHalfDay, days, body.Reason!.Trim(), body.DocumentId, (body.More ?? new()).Checked(body.IsHalfDay));

    internal void Approve() => State = LeaveState.Approved;
    internal void Cancel() => State = LeaveState.Cancelled;

    internal void Return(DateOnly backOn, decimal days)
    {
        ReturnedOn = backOn;
        if (backOn <= To)
            (To, Days) = (backOn.AddDays(-1), days);
    }
}

/// <summary>A document for a leave, such as a medical certificate. Only HR and the person who gave it can open it.</summary>
public sealed class LeaveDocument(Guid? employmentId, string addedBy, string fileName, string contentType, byte[] content, DateTimeOffset addedAt) : TenantEntity
{
    public const int MaxBytes = 5 * 1024 * 1024;

    public Guid? EmploymentId { get; private set; } = employmentId;
    public string AddedBy { get; private set; } = addedBy;
    [Sensitive] public string FileName { get; private set; } = fileName;
    public string ContentType { get; private set; } = contentType;
    [Sensitive] public byte[] Content { get; private set; } = content;
    public DateTimeOffset AddedAt { get; private set; } = addedAt;
}
