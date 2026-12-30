using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Assets;

/// <summary>Lent things to give back, and things that need their service.</summary>
internal sealed class DueThings(HrmsDbContext db, AssetService service, ICurrentUser user, IEmployeeDirectory employees) : IOpenMatters
{
    public async Task<IReadOnlyList<Matter>> MattersAsync(DateOnly until, CancellationToken ct)
    {
        var (isKeeper, me) = (service.IsKeeper, user.EmploymentId);
        var lent = await (from h in db.Set<Handover>() join a in db.Set<Asset>() on h.AssetId equals a.Id where h.ReturnedOn == null && h.DueBack <= until && (isKeeper || (me != null && h.EmploymentId == me))
                          select new { h.EmploymentId, a.Id, a.Tag, a.Name, Due = h.DueBack!.Value }).ToListAsync(ct);
        var names = await employees.NamesAsync(lent.Select(h => h.EmploymentId).Distinct().ToList(), ct);
        var all = lent.Select(h => new Matter("GiveBack", $"{h.Tag}: {h.Name}", names.GetValueOrDefault(h.EmploymentId), h.EmploymentId == me ? null : names.GetValueOrDefault(h.EmploymentId), h.Due, isKeeper ? $"/assets-admin/{h.Id}" : "/assets")).ToList();
        if (isKeeper)
            all.AddRange((await db.Set<Asset>().Where(a => a.State != AssetState.Retired && a.State != AssetState.Lost && a.State != AssetState.InRepair && a.NextService <= until).Select(a => new { a.Id, a.Tag, a.Name, Due = a.NextService!.Value }).ToListAsync(ct))
                .Select(a => new Matter("Service", $"{a.Tag}: {a.Name}", null, null, a.Due, $"/assets-admin/{a.Id}")));
        return all;
    }
}
