using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Hrms.Knowledge;

/// <summary>Keeps the vector database the same as SQL Server, also after it was away, was emptied or a backup was put back.</summary>
internal sealed class PolicyIndex(HrmsDbContext db, ICurrentUser user, ITextEmbedding embedding, VectorStore store, ILogger<PolicyIndex> logger) : IBackgroundWork
{
    private const int Batch = 100;

    public async Task RunAsync(CancellationToken ct)
    {
        if (!store.IsOn || embedding.Model is not { } model)
            return;
        var prepared = db.Set<Passage>().AsNoTracking().Where(p => p.VectorModel == model && p.Vector != null);
        var ids = await prepared.OrderBy(p => p.Id).Select(p => p.Id).ToListAsync(ct);
        if (ids.Count == 0)
            return;
        var isMade = false;
        foreach (var some in ids.Chunk(Batch))
        {
            if (!isMade)
            {
                var first = some[0];
                await store.EnsureAsync(model, (await prepared.Where(p => p.Id == first).Select(p => p.Vector!).SingleAsync(ct)).Length / sizeof(float), ct);
                isMade = true;
            }
            var known = await store.KnownAsync(model, user.TenantId, some, ct);
            var missing = some.Where(id => !known.Contains(id)).ToList();
            if (missing.Count == 0)
                continue;
            var rows = await (from p in prepared
                              join v in db.Set<PolicyVersion>() on p.VersionId equals v.Id
                              where missing.Contains(p.Id)
                              select new { p.Id, p.Vector, v.PolicyId, p.VersionId, v.Number, v.EffectiveFrom, p.Page }).ToListAsync(ct);
            await store.SaveAsync(model, user.TenantId, rows.Select(r => new VectorPoint(r.Id, Passages.ToVector(r.Vector!), r.PolicyId, r.VersionId, r.Number, r.EffectiveFrom, r.Page)), ct);
        }
        await store.KeepOnlyAsync(model, user.TenantId, ids, ct);
    }

    /// <summary>The same right after passages were prepared. When it fails, the next background round does it.</summary>
    public async Task TryAsync(CancellationToken ct)
    {
        try
        {
            await RunAsync(ct);
        }
        catch (Exception e) when (VectorStore.IsFailure(e, ct))
        {
            logger.LogWarning(e, "The vector database could not be brought up to date");
        }
    }

    /// <summary>The closest passages, best first, or null when the vector database is off or away and the caller must compare by itself.</summary>
    public async Task<IReadOnlyList<Guid>?> FindAsync(IReadOnlyCollection<Guid> versions, float[] vector, CancellationToken ct)
    {
        if (!store.IsOn || embedding.Model is not { } model)
            return null;
        try
        {
            return await store.FindAsync(model, user.TenantId, versions, vector, ct);
        }
        catch (Exception e) when (VectorStore.IsFailure(e, ct))
        {
            logger.LogWarning(e, "The vector database did not answer; the search went on without it");
            return null;
        }
    }
}
