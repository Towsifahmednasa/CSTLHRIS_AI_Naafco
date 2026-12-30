using System.Security.Cryptography;
using System.Text;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Time;

public sealed record NewShift(string Code, ShiftRules Rules);
public sealed record HolidayBody(DateOnly Date, string Name, string? NameBn);
public sealed record SettingsBody(List<DayOfWeek>? WeeklyOff, Guid DefaultShiftId, WebPunch WebPunch, DateOnly? StartsOn, bool OvertimeNeedsApproval, bool WantsPhoto = false, int PhotoDays = 90, RosterRules? Roster = null);
public sealed record SiteBody(string Name, double Latitude, double Longitude, int RadiusMetres, bool IsActive = true);
public sealed record DeviceBody(string Code, string Name);
public sealed record ActiveBody(bool IsActive);
public sealed record ShiftAssignmentBody(Guid EmploymentId, Guid ShiftId, DateOnly From);
public sealed record DevicePunch(string EmployeeNo, string At);
public sealed record DevicePunches(List<DevicePunch>? Punches);

public static class TimeSetup
{
    internal static void MapTimeSetup(this RouteGroupBuilder time)
    {
        // Names and times are for everybody; what the clocks and sites are is for HR.
        time.MapGet("/setup", async (HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var hr = user.IsHr();
            var s = await db.Set<TimeSettings>().AsNoTracking().SingleAsync(ct);
            var bangla = user.Language == "bn";
            return new
            {
                Settings = new SettingsBody(s.WeeklyOff, s.DefaultShiftId, s.WebPunch, s.StartsOn, s.OvertimeNeedsApproval, s.WantsPhoto, s.PhotoDays, s.Roster),
                Shifts = (await db.Set<Shift>().AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct)).Select(x => new
                {
                    x.Id, x.Code, Name = bangla ? x.NameBn ?? x.Name : x.Name, NameEn = x.Name, x.NameBn, x.Start, x.End, x.BreakMinutes, x.GraceMinutes, x.OvertimeAfterMinutes, x.IsActive,
                }),
                Holidays = (await db.Set<Holiday>().AsNoTracking().OrderBy(h => h.Date).ToListAsync(ct)).Select(h => new { h.Id, h.Date, Name = bangla ? h.NameBn ?? h.Name : h.Name }),
                LeaveTypes = hr ? await db.Set<LeaveType>().AsNoTracking().OrderBy(t => t.Code).Select(t => new { t.Id, t.Code, t.Rules }).ToListAsync(ct) : [],
                Sites = hr ? await db.Set<WorkSite>().AsNoTracking().OrderBy(x => x.Name).Select(x => new { x.Id, x.Name, x.Latitude, x.Longitude, x.RadiusMetres, x.IsActive }).ToListAsync(ct) : [],
                Devices = hr ? await db.Set<ClockDevice>().AsNoTracking().OrderBy(d => d.Code).Select(d => new { d.Id, d.Code, d.Name, d.IsActive, d.LastSeenAt }).ToListAsync(ct) : [],
            };
        });

        time.MapPut("/settings", async (SettingsBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            if (!await db.Set<Shift>().AnyAsync(s => s.Id == body.DefaultShiftId && s.IsActive, ct))
                throw new NotFoundException("Shift");
            (await db.Set<TimeSettings>().SingleAsync(ct)).Set(body);
            await db.SaveChangesAsync(ct);
            return body;
        });

        time.MapPost("/shifts", (NewShift body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) => Add(new Shift(TimeModule.Text(body.Code), Clean(body.Rules)), db, user, ct));
        time.MapPut("/shifts/{id:guid}", async (Guid id, ShiftRules body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            if (!body.IsActive && await db.Set<TimeSettings>().AnyAsync(s => s.DefaultShiftId == id, ct))
                throw new DomainException("time.default_shift", "Choose another usual shift first.");
            return await Change<Shift>(id, s => s.Set(Clean(body)), db, user, ct);
        });

        time.MapPost("/holidays", (HolidayBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
            Add(new Holiday(body.Date, TimeModule.Text(body.Name), TimeModule.Optional(body.NameBn)), db, user, ct));
        time.MapDelete("/holidays/{id:guid}", async (Guid id, HrmsDbContext db, ICurrentUser user, Months months, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            var holiday = await db.Set<Holiday>().SingleOrDefaultAsync(h => h.Id == id, ct) ?? throw new NotFoundException("Holiday");
            await months.RequireOpenAsync(holiday.Date, holiday.Date, ct);
            db.Remove(holiday);
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });

        time.MapPost("/sites", (SiteBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) => Add(new WorkSite(body with { Name = TimeModule.Text(body.Name) }), db, user, ct));
        time.MapPut("/sites/{id:guid}", (Guid id, SiteBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
            Change<WorkSite>(id, s => s.Set(body with { Name = TimeModule.Text(body.Name) }), db, user, ct));

        // The key is shown this once. Whoever loses it makes a new one.
        time.MapPost("/devices", async (DeviceBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var key = NewKey();
            var device = new ClockDevice(TimeModule.Text(body.Code), TimeModule.Text(body.Name), Hash(key));
            await Add(device, db, user, ct);
            return Results.Json(new { device.Id, Key = key }, statusCode: StatusCodes.Status201Created);
        });
        time.MapPost("/devices/{id:guid}/key", async (Guid id, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var key = NewKey();
            await Change<ClockDevice>(id, d => d.KeyHash = Hash(key), db, user, ct);
            return new { Key = key };
        });
        time.MapPut("/devices/{id:guid}", (Guid id, ActiveBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
            Change<ClockDevice>(id, d => d.IsActive = body.IsActive, db, user, ct));

        time.MapGet("/shift-assignments", async (Guid employmentId, HrmsDbContext db, IEmployeeDirectory employees, BusinessCalendar calendar, CancellationToken ct) =>
        {
            await employees.GetVisibleAsync(employmentId, calendar.Today, ct);
            return await db.Set<ShiftAssignment>().Where(a => a.EmploymentId == employmentId).OrderByDescending(a => a.From).Select(a => new { a.Id, a.ShiftId, a.From }).ToListAsync(ct);
        });
        time.MapPost("/shift-assignments", async (
            ShiftAssignmentBody body, HrmsDbContext db, ICurrentUser user, IEmployeeDirectory employees, Months months, BusinessCalendar calendar, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            await employees.GetVisibleAsync(body.EmploymentId, calendar.Today, ct);
            if (!await db.Set<Shift>().AnyAsync(s => s.Id == body.ShiftId && s.IsActive, ct))
                throw new NotFoundException("Shift");
            await months.RequireOpenAsync(body.From, body.From > calendar.Today ? body.From : calendar.Today, ct);
            var same = await db.Set<ShiftAssignment>().SingleOrDefaultAsync(a => a.EmploymentId == body.EmploymentId && a.From == body.From, ct);
            if (same is null)
                db.Add(new ShiftAssignment(body.EmploymentId, body.ShiftId, body.From));
            else
                same.ShiftId = body.ShiftId;
            await db.SaveChangesAsync(ct);
            return body;
        });
    }

    /// <summary>For clocks on the wall. The company stands in the address and the clock proves itself with its key.</summary>
    public static void MapClock(this IEndpointRouteBuilder clock) =>
        clock.MapPost("/punches", async ([FromHeader(Name = "X-Device-Key")] string? key, DevicePunches body, HrmsDbContext db, AttendanceService service, BusinessCalendar calendar, CancellationToken ct) =>
        {
            var hash = Hash(key ?? "");
            var device = await db.Set<ClockDevice>().AsNoTracking().SingleOrDefaultAsync(d => d.KeyHash == hash && d.IsActive, ct) ?? throw new ForbiddenException("This device is not known.");
            if (body.Punches is not { Count: > 0 and <= 5000 } punches)
                throw new DomainException("time.import_size", "Send 1 to 5000 punches at once.");
            var (good, problems) = (new List<PunchLine>(), new List<ImportProblem>());
            for (var i = 0; i < punches.Count; i++)
            {
                var text = $"{punches[i]?.EmployeeNo},{punches[i]?.At}";
                if (service.Moment(punches[i]?.At) is { } at && punches[i].EmployeeNo is { Length: > 0 } no)
                    good.Add(new(i + 1, text, no, at));
                else
                    problems.Add(new(i + 1, text, "format"));
            }
            var result = await service.SaveAsync(good, problems, PunchSource.Device, device.Id, ct);
            var now = calendar.Now;
            await db.Set<ClockDevice>().Where(d => d.Id == device.Id).ExecuteUpdateAsync(set => set.SetProperty(d => d.LastSeenAt, now), ct);
            return result;
        });

    private static ShiftRules Clean(ShiftRules rules) => rules with { Name = TimeModule.Text(rules.Name), NameBn = TimeModule.Optional(rules.NameBn) };

    private static string NewKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

    /// <summary>The key is long and random, so a plain hash is enough.</summary>
    private static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    internal static async Task<IResult> Add<T>(T entity, HrmsDbContext db, ICurrentUser user, CancellationToken ct) where T : TenantEntity
    {
        user.RequireRole(Roles.HrAdmin);
        db.Add(entity);
        await db.SaveChangesAsync(ct);
        return Results.Json(new { entity.Id }, statusCode: StatusCodes.Status201Created);
    }

    internal static async Task<object> Change<T>(Guid id, Action<T> change, HrmsDbContext db, ICurrentUser user, CancellationToken ct) where T : TenantEntity
    {
        user.RequireRole(Roles.HrAdmin);
        change(await db.Set<T>().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException(typeof(T).Name));
        await db.SaveChangesAsync(ct);
        return new { Id = id };
    }
}
