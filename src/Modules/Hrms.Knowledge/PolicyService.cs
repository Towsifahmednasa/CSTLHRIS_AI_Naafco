using System.ComponentModel;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Knowledge;

/// <summary>A passage as the search shows it.</summary>
public sealed record FoundPassage(Guid Id, Guid VersionId, int Page, string Text, byte[]? Vector);

internal sealed class PolicyService(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IEmployeeDirectory employees, ITextEmbedding embedding, PolicyIndex index)
{
    /// <summary>Policies this person may read. HR also sees drafts and retired ones.</summary>
    public async Task<IQueryable<Policy>> ReadableAsync(CancellationToken ct)
    {
        var all = db.Set<Policy>().AsNoTracking();
        if (user.IsHr())
            return all;
        var manages = user.IsInRole(Roles.Management) || (user.EmploymentId is { } me && await employees.HasReportsAsync(me, ct));
        var today = calendar.Today;
        return all.Where(p => !p.IsRetired && (p.Audience == Audience.Everyone || (manages && p.Audience == Audience.Managers))
            && p.Versions.Any(v => v.PublishedAt != null && v.EffectiveFrom <= today));
    }

    /// <summary>The version in force today: the newest published one that has begun.</summary>
    public async Task<Dictionary<Guid, PolicyVersion>> CurrentAsync(IReadOnlyCollection<Guid> policyIds, CancellationToken ct)
    {
        var today = calendar.Today;
        return (await db.Set<PolicyVersion>().AsNoTracking()
                .Where(v => policyIds.Contains(v.PolicyId) && v.PublishedAt != null && v.EffectiveFrom <= today).ToListAsync(ct))
            .GroupBy(v => v.PolicyId).ToDictionary(g => g.Key, g => g.OrderBy(v => v.EffectiveFrom).ThenBy(v => v.Number).Last());
    }

    public async Task<PolicyVersion> LoadVersion(Guid id, CancellationToken ct)
    {
        var version = await db.Set<PolicyVersion>().SingleOrDefaultAsync(v => v.Id == id, ct) ?? throw new NotFoundException("Policy");
        if (!await (await ReadableAsync(ct)).AnyAsync(p => p.Id == version.PolicyId, ct)
            || (!user.IsHr() && (version.PublishedAt is null || version.EffectiveFrom > calendar.Today)))
            throw new NotFoundException("Policy");
        return version;
    }

    public async Task PublishAsync(Guid versionId, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin);
        (await LoadVersion(versionId, ct)).Publish(user.DisplayName, calendar.Now);
        await db.SaveChangesAsync(ct);
    }

    public async Task ConfirmAsync(Guid versionId, CancellationToken ct)
    {
        var me = user.EmploymentId ?? throw new DomainException("time.no_employee", "This account is not linked to an employee.");
        var version = await LoadVersion(versionId, ct);
        if (version.PublishedAt is null)
            throw new NotFoundException("Policy");
        if (!await db.Set<Confirmation>().AnyAsync(c => c.VersionId == versionId && c.EmploymentId == me, ct))
            db.Add(new Confirmation(versionId, me, calendar.Now));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Works out the meaning of passages that have none from the present model. Returns how many were done.</summary>
    public async Task<int> PrepareSearchAsync(CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin);
        if (embedding.Model is not { } model)
            throw new DomainException("assistant.not_set_up", "The AI service is not set up.");
        var done = 0;
        while (await db.Set<Passage>().Where(p => p.VectorModel != model).OrderBy(p => p.Id).Take(100).ToListAsync(ct) is { Count: > 0 } batch)
        {
            var vectors = await embedding.EmbedAsync(batch.Select(p => p.Text).ToList(), ct);
            for (var i = 0; i < batch.Count; i++)
                batch[i].SetVector(model, vectors[i]);
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
            done += batch.Count;
        }
        await index.TryAsync(ct);
        return done;
    }

    public async Task<IReadOnlyList<(PolicyVersion Version, string Title, FoundPassage Passage)>> SearchAsync(string query, int take, CancellationToken ct)
    {
        // Who may read what is decided here, before any search.
        var policies = await (await ReadableAsync(ct)).Where(p => !p.IsRetired).ToDictionaryAsync(p => p.Id, ct);
        var versions = (await CurrentAsync(policies.Keys, ct)).Values.ToDictionary(v => v.Id);
        var ids = versions.Keys.ToList();
        var readable = db.Set<Passage>().AsNoTracking().Where(p => ids.Contains(p.VersionId));
        var model = embedding.Model;
        var vector = model is not null && await readable.AnyAsync(p => p.VectorModel == model, ct) ? (await embedding.EmbedAsync([query], ct))[0] : [];
        var closest = vector.Length > 0 ? await index.FindAsync(ids, vector, ct) : null;
        var compare = vector.Length > 0 && closest is null;
        var passages = await readable.Select(p => new FoundPassage(p.Id, p.VersionId, p.Page, p.Text, compare && p.VectorModel == model ? p.Vector : null)).ToDictionaryAsync(p => p.Id, ct);
        string Title(FoundPassage p) => policies[versions[p.VersionId].PolicyId] is var policy && user.Language == "bn" ? policy.TitleBn ?? policy.Title : policy.Title;
        return Passages.Find(passages.Values.Select(p => new SearchPassage(p.Id, Title(p), p.Text, p.Vector is null ? default : Passages.ToVector(p.Vector))).ToList(), query, vector, take, closest)
            .Select(f => (versions[passages[f.Id].VersionId], f.Title, passages[f.Id])).ToList();
    }
}

internal sealed class Knowledge(PolicyService service) : IKnowledge
{
    public async Task<IReadOnlyList<PolicyPassage>> PoliciesAsync(string query, int take, CancellationToken ct) =>
        (await service.SearchAsync(query, take, ct)).Select(f => new PolicyPassage(f.Title, f.Version.Number, f.Passage.Page, f.Passage.Text, $"/policies/{f.Version.PolicyId}")).ToList();

    public IReadOnlyList<Guid> Rank(IReadOnlyList<SearchText> texts, string query, int take) =>
        Passages.Find(texts.Select(t => new SearchPassage(t.Id, t.Title, t.Text, default)).ToList(), query, default, take).Select(p => p.Id).ToList();
}

internal sealed class PolicyConfirmations(HrmsDbContext db, ICurrentUser user, PolicyService service, IEmployeeDirectory employees, IAccountDirectory accounts) : IPolicyConfirmations
{
    public async Task<IReadOnlyList<PolicyReading>> StateAsync(CancellationToken ct)
    {
        var policies = await db.Set<Policy>().AsNoTracking().Where(p => p.NeedsConfirmation && !p.IsRetired).ToListAsync(ct);
        var current = await service.CurrentAsync(policies.Select(p => p.Id).ToList(), ct);
        var ids = current.Values.Select(v => v.Id).ToList();
        var confirmed = (await db.Set<Confirmation>().Where(c => ids.Contains(c.VersionId)).Select(c => new { c.VersionId, c.EmploymentId }).ToListAsync(ct)).ToLookup(c => c.VersionId, c => c.EmploymentId);
        var people = await employees.EveryoneAsync(ct);
        // The same people who may read it: see PolicyService.ReadableAsync.
        var leaders = people.Select(p => p.ManagerId).OfType<Guid>().ToHashSet();
        var hr = (await accounts.FindAsync([], [Roles.HrAdmin, Roles.HrHead], ct)).Select(a => a.EmploymentId).OfType<Guid>().ToHashSet();
        var top = (await accounts.FindAsync([], [Roles.Management], ct)).Select(a => a.EmploymentId).OfType<Guid>().ToHashSet();
        return policies.Where(p => current.ContainsKey(p.Id)).OrderBy(p => p.Code).Select(p =>
        {
            var version = current[p.Id];
            var needed = people.Where(e => p.Audience switch { Audience.Everyone => true, Audience.Managers => leaders.Contains(e.Id) || top.Contains(e.Id) || hr.Contains(e.Id), _ => hr.Contains(e.Id) }).Select(e => e.Id).ToList();
            var done = confirmed[version.Id].ToHashSet();
            return new PolicyReading(p.Id, user.Language == "bn" ? p.TitleBn ?? p.Title : p.Title, version.Number, version.EffectiveFrom, needed.Count, needed.Count(done.Contains), needed.Where(e => !done.Contains(e)).ToList());
        }).ToList();
    }
}

internal sealed class PolicyTools(PolicyService service) : IAssistantTools
{
    private readonly List<(AssistantSource Source, Guid PassageId)> _shown = [];

    public IEnumerable<AssistantTool> Tools =>
    [
        new("search_policies", "Searches the company's policies in force today and returns passages, each with the number to cite. "
            + "If nothing fits, try once more with other words, in the other language (English or Bangla).", Search),
    ];

    public IReadOnlyList<AssistantSource> Sources => _shown.Select(s => s.Source).ToList();

    private async Task<object> Search([Description("The subject in a few words, such as: maternity leave length.")] string query, CancellationToken ct)
    {
        var found = await service.SearchAsync(query, 6, ct);
        return new
        {
            Passages = found.Select(f =>
            {
                var index = _shown.FindIndex(s => s.PassageId == f.Passage.Id);
                if (index < 0)
                {
                    index = _shown.Count;
                    _shown.Add((new AssistantSource(index + 1, f.Version.Id, f.Title, f.Version.Number, f.Passage.Page), f.Passage.Id));
                }
                return new { Number = index + 1, Policy = f.Title, f.Version.EffectiveFrom, f.Passage.Page, f.Passage.Text };
            }).ToList(),
        };
    }
}
