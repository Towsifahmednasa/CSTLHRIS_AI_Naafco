using System.Numerics.Tensors;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Hrms.Knowledge;

public sealed record SearchPassage(Guid Id, string Title, string Text, ReadOnlyMemory<float> Vector);

/// <summary>Cuts texts into passages and finds the right ones again. Only arithmetic, no database.</summary>
public static partial class Passages
{
    public const int MaxLength = 1200;

    /// <summary>Below this likeness two texts are about different things.</summary>
    public const double LeastMeaning = 0.3;

    /// <summary>How many of each list, by words and by meaning, are put together.</summary>
    public const int Candidates = 30;

    /// <summary>Whole paragraphs up to the limit. The last paragraph is repeated in the next passage, so that no rule loses its beginning.</summary>
    public static IEnumerable<string> Split(string page)
    {
        var current = new List<string>();
        var isNew = false;
        foreach (var part in page.Split('\n').Select(l => Spaces().Replace(l, " ").Trim()).Where(l => l.Length > 0).SelectMany(Pieces))
        {
            if (current.Count > 0 && current.Sum(p => p.Length + 1) + part.Length > MaxLength)
            {
                yield return string.Join('\n', current);
                var last = current[^1];
                current = last.Length + part.Length + 1 <= MaxLength / 2 ? [last] : [];
            }
            current.Add(part);
            isNew = true;
        }
        if (isNew)
            yield return string.Join('\n', current);

        static IEnumerable<string> Pieces(string line)
        {
            for (var i = 0; i < line.Length;)
            {
                var length = Math.Min(MaxLength / 2, line.Length - i);
                if (i + length < line.Length && line.LastIndexOf(' ', i + length - 1, length) is var space && space > i)
                    length = space - i;
                yield return line.Substring(i, length).Trim();
                i += length;
            }
        }
    }

    /// <summary>
    /// The best passages by words and by meaning together. A passage high in either list comes first; one that shares no word
    /// and has no close meaning is left out, because a wrong passage is worse than none.
    /// </summary>
    /// <param name="closest">The passages by meaning, best first, when a vector database has already found them.</param>
    public static IReadOnlyList<SearchPassage> Find(IReadOnlyList<SearchPassage> all, string query, ReadOnlyMemory<float> queryVector, int take, IReadOnlyList<Guid>? closest = null)
    {
        var words = Words(query).Distinct().ToList();
        var texts = all.Select(p => Words(p.Title + " " + p.Text).ToList()).ToList();
        var average = texts.Count == 0 ? 1 : Math.Max(1, texts.Average(t => t.Count));
        var spread = words.ToDictionary(w => w, w => texts.Count(t => t.Contains(w)));

        // BM25, the usual measure for word search.
        double ByWords(List<string> text) => words.Sum(w =>
        {
            var count = text.Count(t => t == w);
            var rarity = Math.Log(1 + (all.Count - spread[w] + 0.5) / (spread[w] + 0.5));
            return rarity * count * 2.2 / (count + 1.2 * (0.25 + 0.75 * text.Count / average));
        });
        double ByMeaning(SearchPassage p) => queryVector.Length > 0 && p.Vector.Length == queryVector.Length
            ? TensorPrimitives.CosineSimilarity(p.Vector.Span, queryVector.Span) : 0;

        var scores = new Dictionary<Guid, double>();
        Add(all.Select((p, i) => (p, Score: ByWords(texts[i]))).Where(x => x.Score > 0));
        if (closest is null)
            Add(all.Select(p => (p, Score: ByMeaning(p))).Where(x => x.Score >= LeastMeaning));
        else
            Add(all.Join(closest.Select((id, place) => (id, place)), p => p.Id, c => c.id, (p, c) => (p, Score: -(double)c.place)));
        return all.Where(p => scores.ContainsKey(p.Id)).OrderByDescending(p => scores[p.Id]).Take(take).ToList();

        void Add(IEnumerable<(SearchPassage Passage, double Score)> ranked)
        {
            foreach (var (item, rank) in ranked.OrderByDescending(x => x.Score).Take(Candidates).Select((x, rank) => (x.Passage, rank)))
                scores[item.Id] = scores.GetValueOrDefault(item.Id) + 1.0 / (60 + rank);
        }
    }

    public static float[] ToVector(byte[] bytes) => MemoryMarshal.Cast<byte, float>(bytes).ToArray();

    // Marks belong to the word: without them Bangla vowels would cut it in pieces.
    private static IEnumerable<string> Words(string text) =>
        Word().Matches(text.ToLowerInvariant()).Select(m => m.Value).Where(w => w.Length > 1 && !Common.Contains(w));

    private static readonly HashSet<string> Common =
    [
        "the", "is", "are", "was", "of", "to", "in", "on", "for", "and", "or", "an", "be", "by", "it", "at", "as", "do", "does", "how", "what", "when", "who", "which",
        "can", "my", "our", "we", "you", "with", "from", "this", "that", "about", "say", "policy", "company",
        "কি", "কী", "কত", "কে", "আমার", "আমাদের", "এই", "ও", "এবং", "বা", "হয়", "হবে", "করে", "করা", "জন্য", "থেকে", "নীতি", "নীতিমালা",
    ];

    [GeneratedRegex(@"[\p{L}\p{M}\p{N}]+")]
    private static partial Regex Word();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
