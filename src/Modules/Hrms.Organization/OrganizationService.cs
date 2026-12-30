using System.Text.Json;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Organization;

/// <summary>Changes units and positions, today or on a later date, and keeps every state they had.</summary>
public sealed class OrganizationService(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IPositionDirectory positions, IEmployeeDirectory employees)
    : IBackgroundWork
{
    public async Task<Guid> AddUnitAsync(string code, UnitData data, DateOnly from, CancellationToken ct)
    {
        await using var transaction = await Begin(ct);
        var unit = new Department(code, data);
        await CheckUnit(unit.Id, data, ct);
        return await Add(unit, unit.Id, data, from, transaction, ct);
    }

    public async Task<Guid> AddPositionAsync(string code, PositionData data, DateOnly from, CancellationToken ct)
    {
        await using var transaction = await Begin(ct);
        var position = new Position(code, data);
        await CheckPosition(position.Id, data, ct);
        return await Add(position, position.Id, data, from, transaction, ct);
    }

    // For an import, which holds the transaction and adds many.

    internal async Task<Guid> ImportUnitAsync(string code, UnitData data, CancellationToken ct)
    {
        var unit = new Department(code, data);
        await CheckUnit(unit.Id, data, ct);
        db.AddRange(unit, Version(unit.Id, calendar.Today, data, true));
        await db.SaveChangesAsync(ct);
        return unit.Id;
    }

    internal async Task<Guid> ImportPositionAsync(string code, PositionData data, CancellationToken ct)
    {
        var position = new Position(code, data);
        await CheckPosition(position.Id, data, ct);
        db.AddRange(position, Version(position.Id, calendar.Today, data, true));
        await db.SaveChangesAsync(ct);
        return position.Id;
    }

    public async Task ChangeUnitAsync(Guid id, UnitData data, DateOnly from, CancellationToken ct)
    {
        await using var transaction = await Begin(ct);
        var unit = await db.Set<Department>().SingleOrDefaultAsync(d => d.Id == id, ct) ?? throw new NotFoundException("Unit");
        await CheckUnit(id, data, ct);
        await Plan(id, unit.Data, data, from, () => ApplyUnit(unit, data, ct), ct);
        await transaction.CommitAsync(ct);
    }

    public async Task ChangePositionAsync(Guid id, PositionData data, DateOnly from, CancellationToken ct)
    {
        await using var transaction = await Begin(ct);
        var position = await db.Set<Position>().SingleOrDefaultAsync(p => p.Id == id, ct) ?? throw new NotFoundException("Position");
        await CheckPosition(id, data, ct);
        await Plan(id, position.Data, data, from, () => ApplyPosition(position, data, ct), ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>Takes back a change whose day has not come, or that could not be made.</summary>
    public async Task CancelPlannedAsync(Guid subjectId, CancellationToken ct)
    {
        await using var transaction = await Begin(ct);
        db.RemoveRange(await db.Set<OrgVersion>().Where(v => v.SubjectId == subjectId && v.AppliedAt == null).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>Makes the planned changes whose day has come.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        var today = calendar.Today;
        var due = await db.Set<OrgVersion>().Where(v => v.AppliedAt == null && v.EffectiveFrom <= today).OrderBy(v => v.EffectiveFrom).ThenBy(v => v.MadeAt)
            .Select(v => v.Id).ToListAsync(ct);
        foreach (var id in due)
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await db.HoldAsync("organization", ct);
            if (await db.Set<OrgVersion>().SingleOrDefaultAsync(v => v.Id == id && v.AppliedAt == null, ct) is not { } version)
                continue; // taken back in the meantime
            try
            {
                if (await db.Set<Department>().SingleOrDefaultAsync(d => d.Id == version.SubjectId, ct) is { } unit)
                {
                    var data = Read<UnitData>(version.Data);
                    await CheckUnit(unit.Id, data, ct);
                    await ApplyUnit(unit, data, ct);
                }
                else
                {
                    var data = Read<PositionData>(version.Data);
                    await CheckPosition(version.SubjectId, data, ct);
                    await ApplyPosition(await db.Set<Position>().SingleAsync(p => p.Id == version.SubjectId, ct), data, ct);
                }
                version.Applied(calendar.Now);
            }
            catch (DomainException problem)
            {
                version.Failed(problem.Code);
            }
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
    }

    /// <summary>How each unit stood, or will stand, on a day. Units that did not exist yet are left out.</summary>
    public async Task<IReadOnlyList<(Department Unit, UnitData Data)>> UnitsOnAsync(DateOnly on, CancellationToken ct)
    {
        var units = await db.Set<Department>().AsNoTracking().OrderBy(d => d.Code).ToListAsync(ct);
        if (on == calendar.Today)
            return units.Select(u => (u, u.Data)).ToList();
        var ids = units.Select(u => u.Id).ToList();
        var versions = (await db.Set<OrgVersion>().AsNoTracking().Where(v => ids.Contains(v.SubjectId)).ToListAsync(ct)).ToLookup(v => v.SubjectId);
        return units.Where(u => !versions.Contains(u.Id) || versions[u.Id].Any(v => v.EffectiveFrom <= on)).Select(u =>
        {
            var then = versions[u.Id].Where(v => v.EffectiveFrom <= on).OrderBy(v => v.EffectiveFrom).ThenBy(v => v.MadeAt).LastOrDefault();
            return (u, then is null ? u.Data : Read<UnitData>(then.Data));
        }).ToList();
    }

    public static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, JsonSerializerOptions.Web)!;

    private async Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> Begin(CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin);
        var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync("organization", ct); // two moves at once could otherwise make a circle
        return transaction;
    }

    private async Task<Guid> Add(
        TenantEntity entity, Guid id, object data, DateOnly from, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction, CancellationToken ct)
    {
        if (from > calendar.Today)
            throw new DomainException("organization.new_date", "Something new starts today or earlier.");
        db.AddRange(entity, Version(id, from, data, true));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return id;
    }

    private async Task Plan(Guid id, object now, object next, DateOnly from, Func<Task> apply, CancellationToken ct)
    {
        var earlier = await db.Set<OrgVersion>().Where(v => v.SubjectId == id).ToListAsync(ct);
        if (earlier.Any(v => v.AppliedAt is null))
            throw new DomainException("organization.planned", "A change is already planned. Take it back first.");
        if (earlier.Count == 0) // made before versions were kept
            db.Add(Version(id, DateOnly.MinValue, now, true));
        else if (from < earlier.Max(v => v.EffectiveFrom))
            throw new DomainException("organization.date", "The date must not be before the latest change.");
        var isDue = from <= calendar.Today;
        if (isDue)
            await apply();
        db.Add(Version(id, from, next, isDue));
        await db.SaveChangesAsync(ct);
    }

    private OrgVersion Version(Guid id, DateOnly from, object data, bool isApplied)
    {
        var version = new OrgVersion(id, from, JsonSerializer.Serialize(data, data.GetType(), JsonSerializerOptions.Web), user.DisplayName, calendar.Now);
        if (isApplied)
            version.Applied(calendar.Now);
        return version;
    }

    // What must be true on the day of the change itself, and may still be put right before it.

    private async Task ApplyUnit(Department unit, UnitData data, CancellationToken ct)
    {
        if (!data.IsActive && (await db.Set<Department>().AnyAsync(d => d.ParentId == unit.Id && d.IsActive, ct)
            || await db.Set<Position>().AnyAsync(p => p.DepartmentId == unit.Id && p.IsActive, ct)))
            throw new DomainException("unit.not_empty", "Close or move its units and positions first.");
        unit.Set(data);
    }

    private async Task ApplyPosition(Position position, PositionData data, CancellationToken ct)
    {
        await positions.LockAsync(position.Id, ct); // nobody takes a seat while it is being removed
        var taken = await employees.SeatsTakenAsync(position.Id, ct);
        if (data.IsActive ? taken > data.ApprovedHeadcount : taken > 0)
            throw new DomainException("position.held", "More people hold this position than that, now or from a date already approved.");
        position.Set(data);
    }

    private async Task CheckUnit(Guid id, UnitData data, CancellationToken ct)
    {
        if (!Enum.IsDefined(data.Kind))
            throw new DomainException("unit.kind", "Choose the kind of unit.");
        await CheckItem(ListKind.Location, data.LocationId, ct);
        await CheckItem(ListKind.CostCentre, data.CostCentreId, ct);
        if (data.HeadPositionId is { } head && !await db.Set<Position>().AnyAsync(p => p.Id == head && p.IsActive, ct))
            throw new NotFoundException("Position");
        var units = await db.Set<Department>().AsNoTracking().ToDictionaryAsync(d => d.Id, ct);
        if (units.Values.Any(d => d.ParentId == id && d.IsActive && d.Kind < data.Kind))
            throw new DomainException("unit.level", "A unit cannot stand under a narrower one.");
        if (data.ParentId is null)
            return;
        if (!units.TryGetValue(data.ParentId.Value, out var parent) || !parent.IsActive)
            throw new NotFoundException("Unit");
        if (parent.Kind > data.Kind)
            throw new DomainException("unit.level", "A unit cannot stand under a narrower one.");
        for (var above = parent; above is not null; above = above.ParentId is { } next ? units[next] : null)
        {
            if (above.Id == id)
                throw new DomainException("unit.circle", "A unit cannot stand under itself.");
        }
    }

    private async Task CheckPosition(Guid id, PositionData data, CancellationToken ct)
    {
        await CheckItem(ListKind.Location, data.More?.LocationId, ct);
        await CheckItem(ListKind.CostCentre, data.More?.CostCentreId, ct);
        if (!await db.Set<Department>().AnyAsync(d => d.Id == data.DepartmentId && d.IsActive, ct))
            throw new NotFoundException("Unit");
        if (!await db.Set<Grade>().AnyAsync(g => g.Id == data.GradeId, ct))
            throw new NotFoundException("Grade");
        if (data.ApprovedHeadcount < 1)
            throw new DomainException("position.headcount", "Approved headcount must be at least 1.");
        await CheckItem(ListKind.JobFamily, data.JobFamilyId, ct);
        var above = await db.Set<Position>().ToDictionaryAsync(p => p.Id, p => p.ReportsToId, ct);
        if (data.ReportsToId is { } to && !above.ContainsKey(to))
            throw new NotFoundException("Position");
        for (var next = data.ReportsToId; next is { } current; next = above[current])
        {
            if (current == id)
                throw new DomainException("position.circle", "A position cannot report to itself.");
        }
    }

    private async Task CheckItem(ListKind kind, Guid? id, CancellationToken ct)
    {
        if (id is not null && !await db.Set<ListItem>().AnyAsync(i => i.Id == id && i.Kind == kind, ct))
            throw new NotFoundException(kind.ToString());
    }
}
