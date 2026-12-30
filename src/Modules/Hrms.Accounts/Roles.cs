using Hrms.Platform;

namespace Hrms.Accounts;

public sealed record CustomRoleData(string Name, string? NameBn, string? Note, List<Grant> Grants, List<Guid>? UnitIds = null)
{
    public CustomRoleData Checked()
    {
        if (Grants is not { Count: > 0 and <= 100 })
            throw new DomainException("role.empty", "Give the role at least one right.");
        // Looking and changing for the same right are one right: to change.
        var grants = Grants.Select(g => g.Checked()).GroupBy(g => (g.Area, g.Role)).Select(g => new Grant(g.Key.Area, g.Key.Role, g.Any(x => x.CanChange)));
        var units = UnitIds?.Distinct().ToList() ?? [];
        if (units.Count > 50)
            throw new DomainException("role.units", "Choose up to 50 units.");
        // Only these parts ask for whom a right counts. In the others a limited right would do nothing.
        if (units.Count > 0 && grants.Any(g => !Areas.Find(g.Area)!.CanBeLimited || g.Role is not (Roles.HrAdmin or Roles.HrHead)))
            throw new DomainException("role.limited", "A role for a part of the company can have HR rights only in employees, leave, and attendance.");
        return new(Words.Text(Name, 100), Words.Optional(NameBn, 100), Words.Optional(Note, 500), grants.OrderBy(g => g.Area, StringComparer.Ordinal).ThenBy(g => g.Role, StringComparer.Ordinal).ToList(), units);
    }
}

/// <summary>A role that the company has made up: rights of the fixed roles, each in one area. People and other programs can hold it.</summary>
public sealed class CustomRole : TenantEntity
{
    private CustomRole() { }

    public CustomRole(CustomRoleData data) => Set(data);

    public string Name { get; private set; } = "";
    public string? NameBn { get; private set; }
    public string? Note { get; private set; }
    [AuditedList]
    public List<Grant> Grants { get; private set; } = [];
    /// <summary>The units whose people the role is for, with everything below them. Empty: the whole company.</summary>
    [AuditedList]
    public List<Guid> UnitIds { get; private set; } = [];
    public byte[] RowVersion { get; private set; } = [];

    public void Set(CustomRoleData data) 
    {
        var good = data.Checked();
        (Name, NameBn, Note, Grants, UnitIds) = (good.Name, good.NameBn, good.Note, good.Grants, good.UnitIds!);
    }
}
