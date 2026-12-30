using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Engagement;

/// <summary>What every part of this module asks: who the caller is, who is meant, and the settings.</summary>
public sealed class People(HrmsDbContext db, ICurrentUser user, IEmployeeDirectory employees, IPositionDirectory positions)
{
    private IReadOnlyDictionary<Guid, EmployeeInfo>? _everyone;
    private IReadOnlyDictionary<Guid, UnitChoice>? _units;

    public bool IsBangla => user.Language == "bn";

    /// <summary>Reads results of the whole company, but changes nothing.</summary>
    public bool SeesResults => user.IsHr() || user.IsInRole(Roles.Management);

    public void RequireHr() => user.RequireRole(Roles.HrAdmin, Roles.HrHead);
    public void RequireResults() => user.RequireRole(Roles.HrAdmin, Roles.HrHead, Roles.Management);

    public async Task<EngagementSettingsData> SettingsAsync(CancellationToken ct) => (await db.Set<EngagementSettings>().AsNoTracking().SingleAsync(ct)).Data;

    public async Task<IReadOnlyDictionary<Guid, EmployeeInfo>> EveryoneAsync(CancellationToken ct) => _everyone ??= (await employees.EveryoneAsync(ct)).ToDictionary(p => p.Id);
    public async Task<IReadOnlyDictionary<Guid, UnitChoice>> UnitsAsync(CancellationToken ct) => _units ??= (await positions.ChoicesAsync(ct)).Units.ToDictionary(u => u.Id);

    /// <summary>The caller as an employee. An account without one, such as that of an auditor, has nothing to answer or to give.</summary>
    public async Task<EmployeeInfo> MeAsync(CancellationToken ct) => user.EmploymentId is { } me && (await EveryoneAsync(ct)).TryGetValue(me, out var info) ? info
        : throw new DomainException("engagement.not_employee", "This account is not linked to an employee who works here today.");

    public async Task<List<EmployeeInfo>> WhoAsync(Audience audience, CancellationToken ct)
    {
        var units = await UnitsAsync(ct);
        return (await EveryoneAsync(ct)).Values.Where(p => audience.Includes(p, units)).ToList();
    }

    public async Task<bool> IsMeantAsync(Audience audience, CancellationToken ct) =>
        user.EmploymentId is { } me && (await EveryoneAsync(ct)).TryGetValue(me, out var info) && audience.Includes(info, await UnitsAsync(ct));

    public Task<IReadOnlyDictionary<Guid, string>> NamesAsync(IEnumerable<Guid?> ids, CancellationToken ct) => employees.NamesAsync(ids.OfType<Guid>().Distinct().ToList(), ct);
}
