using Hrms.Platform;

namespace Hrms.Engagement;

/// <summary>A company value, a subject of suggestions or a kind of grievance. What is in use is never deleted, only no longer offered.</summary>
/// <param name="Code">Empty for a new one.</param>
public sealed record Listed(string Code, string Name, string? NameBn, bool IsRetired = false)
{
    public string In(bool bangla) => bangla ? NameBn ?? Name : Name;
}

/// <param name="MinimumGroup">Answers of fewer people than this are never shown, not even as a number.</param>
/// <param name="ThanksPerDay">How many recognitions one person can write in a day.</param>
/// <param name="CaseDays">Within so many days a grievance should have an outcome.</param>
/// <param name="ReopenDays">So long the person can say that an outcome does not settle the matter.</param>
public sealed record EngagementSettingsData(
    List<Listed> Values, List<Listed> Subjects, List<Listed> CaseKinds, int MinimumGroup, int ThanksPerDay, bool AnonymousSuggestions, bool AnonymousCases, int CaseDays, int ReopenDays);

public sealed class EngagementSettings(EngagementSettingsData data) : TenantEntity
{
    /// <summary>Below this a single person could be recognised in a result.</summary>
    public const int SmallestGroup = 3;

    private EngagementSettings() : this(null!) { }

    public EngagementSettingsData Data { get; private set; } = data;

    public void Set(EngagementSettingsData d)
    {
        if (d.MinimumGroup is < SmallestGroup or > 50 || d.ThanksPerDay is < 1 or > 100 || d.CaseDays is < 1 or > 365 || d.ReopenDays is < 1 or > 90)
            throw new DomainException("engagement.settings", "Check the numbers. A result needs the answers of at least 3 people.");
        Data = d with { Values = Checked(d.Values, Data.Values), Subjects = Checked(d.Subjects, Data.Subjects), CaseKinds = Checked(d.CaseKinds, Data.CaseKinds) };
    }

    private static List<Listed> Checked(List<Listed>? now, List<Listed> before)
    {
        var list = (now ?? []).Select(v => new Listed(before.Any(b => b.Code == v.Code) ? v.Code : Guid.NewGuid().ToString("N")[..8], Words.Text(v.Name, 100), Words.Optional(v.NameBn, 100), v.IsRetired)).ToList();
        return list.Count <= 30 && list.Any(v => !v.IsRetired) && list.DistinctBy(v => v.Code).Count() == list.Count && before.All(b => list.Any(v => v.Code == b.Code)) ? list
            : throw new DomainException("engagement.list", "Each list needs at least one entry in use. An entry that was used can be switched off, not removed.");
    }
}
