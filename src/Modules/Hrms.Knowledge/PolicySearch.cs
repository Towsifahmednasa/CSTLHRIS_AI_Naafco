using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Knowledge;

/// <summary>Policies in force, by code and title first, and then by what is written in them.</summary>
internal sealed class PolicySearch(HrmsDbContext db, PolicyService service, ICurrentUser user) : ISearch
{
    private const int Around = 60;

    public async Task<IReadOnlyList<Found>> FindAsync(string text, int most, CancellationToken ct)
    {
        var policies = await (await service.ReadableAsync(ct)).Where(p => !p.IsRetired).OrderBy(p => p.Code).ToListAsync(ct);
        var current = await service.CurrentAsync(policies.Select(p => p.Id).ToList(), ct);
        policies.RemoveAll(p => !current.ContainsKey(p.Id));
        bool Fits(string? words) => words?.Contains(text, StringComparison.OrdinalIgnoreCase) == true;
        var found = policies.Where(p => Fits(p.Code) || Fits(p.Title) || Fits(p.TitleBn)).Select(p => Of(p, p.Code)).Take(most).ToList();
        var ids = policies.Where(p => found.All(f => f.Link != Link(p))).ToDictionary(p => current[p.Id].Id);
        var passages = await db.Set<Passage>().AsNoTracking().Where(p => ids.Keys.Contains(p.VersionId) && p.Text.Contains(text)).Select(p => new { p.VersionId, p.Text }).Take(200).ToListAsync(ct);
        return [.. found, .. passages.DistinctBy(p => p.VersionId).Take(most - found.Count).Select(p => Of(ids[p.VersionId], Part(p.Text)))];

        string Link(Policy p) => $"/policies/{current[p.Id].Id}";
        Found Of(Policy p, string note) => new("Policy", user.Language == "bn" ? p.TitleBn ?? p.Title : p.Title, note, Link(p));
        string Part(string words)
        {
            var at = Math.Max(0, words.IndexOf(text, StringComparison.OrdinalIgnoreCase));
            var (from, to) = (Math.Max(0, at - Around), Math.Min(words.Length, at + text.Length + Around));
            return $"{(from > 0 ? "… " : "")}{words[from..to].ReplaceLineEndings(" ").Trim()}{(to < words.Length ? " …" : "")}";
        }
    }
}
