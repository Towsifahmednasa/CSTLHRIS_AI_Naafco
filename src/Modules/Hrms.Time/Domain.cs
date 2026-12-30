using Hrms.Platform;

namespace Hrms.Time;

public enum WebPunch { Off, Anywhere, AtSites }

/// <summary>One row for each customer.</summary>
public sealed class TimeSettings(Guid defaultShiftId) : TenantEntity
{
    public List<DayOfWeek> WeeklyOff { get; private set; } = [DayOfWeek.Friday];

    /// <summary>For everybody who has no shift of their own.</summary>
    public Guid DefaultShiftId { get; private set; } = defaultShiftId;

    /// <summary>Whether people may clock in from the browser. Otherwise only devices and imports count.</summary>
    public WebPunch WebPunch { get; private set; } = WebPunch.Anywhere;

    /// <summary>Days before it are not judged, so that nobody was absent before the clocks were connected. Null: not started yet.</summary>
    public DateOnly? StartsOn { get; private set; }

    /// <summary>Without it every extra minute counts, with it only what was asked for and approved.</summary>
    public bool OvertimeNeedsApproval { get; private set; } = true;

    /// <summary>Whoever clocks in from the browser takes a photo of themselves. A person looks at it when there is a doubt; the program never compares faces.</summary>
    public bool WantsPhoto { get; private set; }

    /// <summary>After so many days the photos are deleted.</summary>
    public int PhotoDays { get; private set; } = 90;

    /// <summary>How the roster is watched, and what work on free days earns.</summary>
    public RosterRules Roster { get; private set; } = new();

    /// <summary>The day on which people were last told about a missing punch.</summary>
    public DateOnly? RemindedOn { get; private set; }

    public void Set(SettingsBody b)
    {
        var off = b.WeeklyOff ?? [];
        if (off.Count > 6 || off.Distinct().Count() != off.Count || !Enum.IsDefined(b.WebPunch))
            throw new DomainException("time.weekly_off", "Choose up to six different days.");
        if (b.PhotoDays is < 7 or > 365)
            throw new DomainException("time.photo_days", "Photos are kept for 7 to 365 days.");
        (WeeklyOff, DefaultShiftId, WebPunch, StartsOn, OvertimeNeedsApproval, WantsPhoto, PhotoDays) =
            (off, b.DefaultShiftId, b.WebPunch, b.StartsOn, b.OvertimeNeedsApproval, b.WantsPhoto, b.PhotoDays);
        Roster = b.Roster?.Checked() ?? Roster;
    }
}

public sealed class Holiday(DateOnly date, string name, string? nameBn) : TenantEntity
{
    public DateOnly Date { get; private set; } = date;
    public string Name { get; private set; } = name;
    public string? NameBn { get; private set; } = nameBn;
}

/// <param name="GraceMinutes">Coming later than this after the start counts as late.</param>
/// <param name="OvertimeAfterMinutes">Staying less than this after the end is not overtime.</param>
public sealed record ShiftRules(string Name, string? NameBn, TimeOnly Start, TimeOnly End, int BreakMinutes, int GraceMinutes, int OvertimeAfterMinutes, bool IsActive = true);

public sealed class Shift : TenantEntity
{
    private Shift() { }

    public Shift(string code, ShiftRules rules)
    {
        Code = code;
        Set(rules);
    }

    public string Code { get; private set; } = "";
    public string Name { get; private set; } = "";
    public string? NameBn { get; private set; }
    public TimeOnly Start { get; private set; }

    /// <summary>On the next day when it is not after the start.</summary>
    public TimeOnly End { get; private set; }
    public int BreakMinutes { get; private set; }
    public int GraceMinutes { get; private set; }
    public int OvertimeAfterMinutes { get; private set; }
    public bool IsActive { get; private set; }

    public void Set(ShiftRules r)
    {
        var length = (int)(r.End - r.Start).TotalMinutes; // TimeOnly counts past midnight by itself
        if (length == 0 || r.BreakMinutes < 0 || r.BreakMinutes >= length || r.GraceMinutes is < 0 or > 240 || r.OvertimeAfterMinutes is < 0 or > 240)
            throw new DomainException("time.shift", "Check the times: the break must be shorter than the shift.");
        (Name, NameBn, Start, End, BreakMinutes, GraceMinutes, OvertimeAfterMinutes, IsActive) =
            (r.Name, r.NameBn, r.Start, r.End, r.BreakMinutes, r.GraceMinutes, r.OvertimeAfterMinutes, r.IsActive);
    }

    public (DateTime Start, DateTime End) On(DateOnly date)
    {
        var start = date.ToDateTime(Start);
        return (start, start + (End - Start));
    }
}

/// <summary>The usual shift of one employee from one day until their next one.</summary>
public sealed class ShiftAssignment(Guid employmentId, Guid shiftId, DateOnly from) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    public Guid ShiftId { get; internal set; } = shiftId;
    public DateOnly From { get; private set; } = from;
}

/// <summary>What the roster says for one day. It counts instead of the usual shift and the weekly day off.</summary>
public sealed class RosterDay(Guid employmentId, DateOnly date, Guid? shiftId) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    public DateOnly Date { get; private set; } = date;

    /// <summary>Null is a day off.</summary>
    public Guid? ShiftId { get; internal set; } = shiftId;
}

/// <summary>A place where people may clock in from the browser.</summary>
public sealed class WorkSite : TenantEntity
{
    private WorkSite() { }

    public WorkSite(SiteBody body) => Set(body);

    public string Name { get; private set; } = "";
    public double Latitude { get; private set; }
    public double Longitude { get; private set; }
    public int RadiusMetres { get; private set; }
    public bool IsActive { get; private set; }

    public void Set(SiteBody b)
    {
        if (b.Latitude is not (>= -90 and <= 90) || b.Longitude is not (>= -180 and <= 180) || b.RadiusMetres is < 30 or > 5000)
            throw new DomainException("time.site", "Enter the position in degrees, and a radius of 30 to 5000 metres.");
        (Name, Latitude, Longitude, RadiusMetres, IsActive) = (b.Name, b.Latitude, b.Longitude, b.RadiusMetres, b.IsActive);
    }

    /// <summary>Metres along the surface of the earth.</summary>
    public double DistanceTo(double latitude, double longitude)
    {
        static double Rad(double degrees) => degrees * Math.PI / 180;
        var (dLat, dLon) = (Rad(latitude - Latitude), Rad(longitude - Longitude));
        var a = Math.Pow(Math.Sin(dLat / 2), 2) + Math.Cos(Rad(Latitude)) * Math.Cos(Rad(latitude)) * Math.Pow(Math.Sin(dLon / 2), 2);
        return 6_371_000 * 2 * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }
}

/// <summary>A clock on the wall that sends its punches by itself. Only a hash of its key is kept.</summary>
public sealed class ClockDevice(string code, string name, string keyHash) : TenantEntity
{
    public string Code { get; private set; } = code;
    public string Name { get; private set; } = name;
    [Sensitive] public string KeyHash { get; internal set; } = keyHash;
    public bool IsActive { get; internal set; } = true;
    public DateTimeOffset? LastSeenAt { get; private set; }
}

public enum PunchSource { Import, Web, Device }

/// <summary>One touch of a clock. Never changed: a mistake is put right with a correction beside it.</summary>
/// <param name="PlaceId">The device, or the site of a punch from the browser. The exact position is not kept.</param>
public sealed class Punch(Guid employmentId, DateTimeOffset at, PunchSource source, Guid? placeId) : TenantEntity, INotAudited
{
    public Guid EmploymentId { get; private set; } = employmentId;
    public DateTimeOffset At { get; private set; } = at;
    public PunchSource Source { get; private set; } = source;
    public Guid? PlaceId { get; private set; } = placeId;
}

/// <summary>What the camera saw when somebody clocked in from the browser. Deleted after some time.</summary>
public sealed class PunchPhoto(Guid punchId, Guid employmentId, DateTimeOffset at, byte[] content) : TenantEntity, INotAudited
{
    public const int MostBytes = 300_000;

    public Guid PunchId { get; private set; } = punchId;
    public Guid EmploymentId { get; private set; } = employmentId;
    public DateTimeOffset At { get; private set; } = at;
    public byte[] Content { get; private set; } = content;
}

/// <summary>Approved times for one day. They count instead of the punches of that day.</summary>
public sealed class DayCorrection(Guid employmentId, DateOnly date) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    public DateOnly Date { get; private set; } = date;
    public DateTime In { get; internal set; }
    public DateTime Out { get; internal set; }
    public Guid RequestId { get; internal set; }
}

/// <summary>Overtime that somebody asked for. Whether it still waits is known by its workflow request.</summary>
public sealed class OvertimeClaim(Guid employmentId, DateOnly date) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    public DateOnly Date { get; private set; } = date;
    public Guid RequestId { get; internal set; }
    public int? ApprovedMinutes { get; internal set; }
}

/// <summary>A month whose attendance is final. Payroll reads the timesheets of closed months only.</summary>
public sealed class ClosedMonth(DateOnly month, string byName, DateTimeOffset at) : TenantEntity
{
    /// <summary>The first day of the month.</summary>
    public DateOnly Month { get; private set; } = month;
    public string ByName { get; private set; } = byName;
    public DateTimeOffset At { get; private set; } = at;
}

/// <summary>What one employee's month came to when it was closed.</summary>
public sealed class Timesheet(Guid employmentId, DateOnly month, AttendanceTotals totals) : TenantEntity
{
    private Timesheet() : this(default, default, null!) { }

    public Guid EmploymentId { get; private set; } = employmentId;
    public DateOnly Month { get; private set; } = month;
    public AttendanceTotals Totals { get; private set; } = totals;
}
