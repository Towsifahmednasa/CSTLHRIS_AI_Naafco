using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Organization;

/// <param name="Names">Of units and positions, so that HR finds them. Other records are only counted.</param>
public sealed record Usage(string Where, int Count, IReadOnlyList<string> Names);

/// <summary>Takes a grade or an entry of a list away for good, but only while nothing points at it, today, in the past or planned.</summary>
internal sealed class Removal(HrmsDbContext db, ICurrentUser user)
{
    public async Task<IReadOnlyList<Usage>> UsesAsync<T>(Guid id, CancellationToken ct) where T : TenantEntity
    {
        user.RequireRole(Roles.HrAdmin);
        if (!await db.Set<T>().AnyAsync(x => x.Id == id, ct))
            throw new NotFoundException("Entry");
        var uses = await db.UsesAsync(id, id.ToString(), ct);
        var bangla = user.Language == "bn";
        var ids = uses.SelectMany(u => u.Records).ToList();
        var subjects = await db.Set<OrgVersion>().Where(v => ids.Contains(v.Id)).Select(v => v.SubjectId).Distinct().ToListAsync(ct);
        ids.AddRange(subjects);
        var names = await db.Set<Department>().Where(d => ids.Contains(d.Id)).Select(d => new { d.Id, Name = bangla ? d.NameBn ?? d.Name : d.Name })
            .Concat(db.Set<Position>().Where(p => ids.Contains(p.Id)).Select(p => new { p.Id, Name = bangla ? p.TitleBn ?? p.Title : p.Title })).ToDictionaryAsync(x => x.Id, x => x.Name, ct);

        // A unit or position that uses it now has a version saying so. It is named once; a version counts by itself only when it is the past or a plan.
        var now = uses.Where(u => u.Where is nameof(Department) or nameof(Position)).SelectMany(u => u.Records).ToHashSet();
        var others = subjects.Where(s => !now.Contains(s)).ToList();
        return uses.Where(u => u.Where != nameof(OrgVersion)).Select(u => new Usage(u.Where, u.Count, u.Records.Select(names.GetValueOrDefault).OfType<string>().ToList()))
            .Concat(others.Count > 0 || (now.Count == 0 && uses.Any(u => u.Where == nameof(OrgVersion)))
                ? [new Usage(nameof(OrgVersion), Math.Max(1, others.Count), others.Select(names.GetValueOrDefault).OfType<string>().ToList())] : []).ToList();
    }

    public async Task<object> RemoveAsync<T>(Guid id, CancellationToken ct) where T : TenantEntity
    {
        user.RequireRole(Roles.HrAdmin);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Whoever wants to use it from now on waits until it is decided, and then finds it gone.
        await db.Set<T>().Where(x => x.Id == id).ExecuteUpdateAsync(x => x.SetProperty(e => e.TenantId, e => e.TenantId), ct);
        if ((await UsesAsync<T>(id, ct)).Count > 0)
            throw new DomainException("entry.in_use", "This entry is in use, so it cannot be removed.");
        db.Remove(await db.Set<T>().SingleAsync(x => x.Id == id, ct));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new { Id = id };
    }
}
