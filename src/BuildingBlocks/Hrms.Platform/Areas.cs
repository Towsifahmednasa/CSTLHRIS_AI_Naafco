using System.Text.Json.Serialization;

namespace Hrms.Platform;

/// <summary>A part of the program that a company can switch off, and for which an own role can hold rights.</summary>
/// <param name="Paths">What the addresses of its API begin with, after the version.</param>
/// <param name="Pages">What its pages in the browser begin with.</param>
/// <param name="Roles">The fixed roles whose rights an own role can hold here. Empty: only the fixed roles count.</param>
/// <param name="CanBeOff">Everything else rests on the areas that cannot.</param>
public sealed record ProgramArea(string Key, string[] Paths, string[] Pages, string[] Roles, bool CanBeOff = true)
{
    /// <summary>Whether an own role for one part of the company works here: whatever this area shows then asks whose HR the caller is.</summary>
    public bool CanBeLimited => Key is "employees" or "leave" or "attendance";
}

/// <summary>What an own role allows: the rights of a fixed role, in one area only, and perhaps only for looking.</summary>
/// <param name="Positions">Set only when an own role is limited to a part of the company: the positions in it. Never stored.</param>
public sealed record Grant(string Area, string Role, bool CanChange, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<Guid>? Positions = null)
{
    public Grant Checked() => Areas.Find(Area) is { } area && area.Roles.Contains(Role) ? this : throw new DomainException("role.grant", "This right does not exist.");
}

/// <summary>Marks a POST that changes nothing, so that a right for looking is enough.</summary>
public sealed class OnlyAsks
{
    public static readonly OnlyAsks Mark = new();
}

public static class Areas
{
    private static readonly string[] Hr = [Roles.HrAdmin, Roles.HrHead];

    public static readonly IReadOnlyList<ProgramArea> All =
    [
        new("employees", ["/employees", "/employee-changes", "/position-holders", "/event-reasons", "/directory", "/tasks", "/task-templates"], ["/employees", "/change", "/tasks"], Hr, false),
        new("organization", ["/organization"], ["/organisation"], [.. Hr, Roles.Management], false),
        new("policies", ["/policies", "/policy-versions"], ["/policies"], Hr, false),
        new("workflow", ["/workflow-definitions"], ["/workflow"], Hr, false),
        new("leave", ["/leave"], ["/leave"], Hr),
        new("attendance", ["/attendance", "/time", "/clock"], ["/attendance", "/time-setup"], Hr),
        new("payroll", ["/payroll", "/raises"], ["/payroll", "/raises", "/pay", "/pay-setup"], [Roles.Payroll, Roles.HrHead]),
        new("loans", ["/loans"], ["/loans"], [Roles.Payroll, Roles.HrHead]),
        new("benefits", ["/benefits"], ["/benefits"], [Roles.Payroll, Roles.HrHead]),
        new("expenses", ["/expenses", "/trips"], ["/expenses"], [Roles.Payroll, Roles.HrHead]),
        new("recruitment", ["/recruitment", "/requisitions", "/applications", "/careers"], ["/recruitment", "/applications", "/jobs", "/interviews"], Hr),
        new("performance", ["/performance", "/skills"], ["/performance", "/performance-setup", "/skills"], Hr),
        new("training", ["/training", "/exams"], ["/training", "/training-admin", "/exams"], [Roles.Training, .. Hr]),
        new("engagement", ["/engagement"], ["/engagement", "/engagement-admin"], [.. Hr, Roles.Cases, Roles.Management]),
        new("helpdesk", ["/helpdesk"], ["/helpdesk"], [Roles.Helpdesk, .. Hr]),
        new("assets", ["/assets"], ["/assets", "/assets-admin"], [Roles.Assets, .. Hr, Roles.Management]),
        new("documents", ["/documents", "/letters", "/retention"], ["/documents", "/documents-admin", "/letters"], Hr),
        new("compliance", ["/compliance"], ["/compliance"], [Roles.Compliance, .. Hr, Roles.Cases, Roles.Management]),
        new("analytics", ["/analytics", "/plans"], ["/analytics"], [.. Hr, Roles.Payroll, Roles.Management]),
        // The assistant reads from every area at once, so a right for one area must not count in it.
        new("assistant", ["/assistant"], ["/ai"], []),
    ];

    /// <summary>Everybody has these, or they belong to the fixed roles alone. A test checks that no address is forgotten.</summary>
    public static readonly string[] Open =
        ["/me", "/setup", "/data-check", "/sign-in", "/oauth", "/sso", "/approvals", "/matters", "/search", "/delegations", "/notifications", "/public-training", "/public-letters", "/accounts", "/access", "/company", "/custom-fields", "/person-form", "/integration", "/audit", "/system"];

    public static ProgramArea? Find(string? key) => All.FirstOrDefault(a => a.Key == key);

    /// <param name="path">Of the API, after the version.</param>
    public static ProgramArea? OfPath(string path) => All.FirstOrDefault(a => a.Paths.Any(p => Begins(path, p)));

    public static ProgramArea? OfPage(string link) => All.FirstOrDefault(a => a.Pages.Any(p => Begins(link, p)));

    private static readonly Dictionary<string, string[]> Modules = new()
    {
        ["Hrms.Time"] = ["leave", "attendance"], ["Hrms.Payroll"] = ["payroll", "loans", "benefits"], ["Hrms.Expenses"] = ["expenses"], ["Hrms.Recruitment"] = ["recruitment"], ["Hrms.Performance"] = ["performance"],
        ["Hrms.Learning"] = ["training"], ["Hrms.Engagement"] = ["engagement"], ["Hrms.Helpdesk"] = ["helpdesk"], ["Hrms.Assets"] = ["assets"], ["Hrms.Records"] = ["documents"], ["Hrms.Compliance"] = ["compliance"], ["Hrms.Analytics"] = ["analytics"],
    };

    /// <summary>Whether every area of the module that this class belongs to is off.</summary>
    public static bool IsOff(Type type, IReadOnlySet<string> off) => Modules.TryGetValue(type.Assembly.GetName().Name!, out var areas) && areas.All(off.Contains);

    public static bool IsOpen(string path) => Open.Any(p => Begins(path, p));

    private static bool Begins(string path, string start) => path.StartsWith(start, StringComparison.OrdinalIgnoreCase) && (path.Length == start.Length || path[start.Length] is '/' or '?');
}
