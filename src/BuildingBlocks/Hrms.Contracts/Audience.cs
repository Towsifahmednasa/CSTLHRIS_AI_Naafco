using Hrms.Platform;

namespace Hrms.Contracts;

/// <summary>Who is meant. Of the lists that are filled a person must be in every one. People named one by one always count.</summary>
/// <param name="UnitIds">With all units below them.</param>
public sealed record Audience(bool Everyone, List<Guid> UnitIds, List<Guid> PositionIds, List<Guid> GradeIds, List<Guid> LocationIds, List<Guid> EmploymentIds, DateOnly? HiredFrom, DateOnly? HiredTo)
{
    public bool HasRule => Everyone || UnitIds.Count + PositionIds.Count + GradeIds.Count + LocationIds.Count > 0 || HiredFrom is not null || HiredTo is not null;

    public bool Includes(EmployeeInfo p, IReadOnlyDictionary<Guid, UnitChoice> units)
    {
        if (EmploymentIds.Contains(p.Id))
            return true;
        if (!HasRule || p.HireDate < HiredFrom || p.HireDate > HiredTo || (PositionIds.Count > 0 && !PositionIds.Contains(p.PositionId)) || (GradeIds.Count > 0 && !GradeIds.Contains(p.GradeId)))
            return false;
        var unit = units.GetValueOrDefault(p.DepartmentId);
        if (LocationIds.Count > 0 && !(unit?.LocationId is { } place && LocationIds.Contains(place)))
            return false;
        if (UnitIds.Count == 0)
            return true;
        for (var steps = 0; unit is not null && steps < 30; unit = unit.ParentId is { } above ? units.GetValueOrDefault(above) : null, steps++)
        {
            if (UnitIds.Contains(unit.Id))
                return true;
        }
        return false;
    }

    public Audience Checked() => (UnitIds?.Count ?? 0) + (PositionIds?.Count ?? 0) + (GradeIds?.Count ?? 0) + (LocationIds?.Count ?? 0) > 500 || EmploymentIds?.Count > 5000 || HiredTo < HiredFrom
        ? throw Nobody()
        : this with { UnitIds = UnitIds ?? [], PositionIds = PositionIds ?? [], GradeIds = GradeIds ?? [], LocationIds = LocationIds ?? [], EmploymentIds = EmploymentIds?.Distinct().ToList() ?? [] } is var a && (a.HasRule || a.EmploymentIds.Count > 0)
            ? a : throw Nobody();

    private static DomainException Nobody() => new("training.audience", "Choose who is meant.");
}
