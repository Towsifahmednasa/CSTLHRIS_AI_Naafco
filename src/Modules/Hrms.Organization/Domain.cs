using System.Text.Json.Serialization;
using Hrms.Contracts;
using Hrms.Platform;

namespace Hrms.Organization;

/// <summary>From the widest to the narrowest. A unit may stand under one of the same kind, never under a narrower one.</summary>
public enum UnitKind { Company, LegalEntity, BusinessUnit, Division, Department, Section }

/// <summary>Everything about a unit that can change from a date.</summary>
public sealed record UnitData(
    string Name, string? NameBn, UnitKind Kind, Guid? ParentId, Guid? LocationId, Guid? CostCentreId, Guid? HeadPositionId, bool IsActive = true);

[JsonConverter(typeof(JsonStringEnumConverter<PositionKind>))]
public enum PositionKind { Regular, Temporary, Seasonal, Project }

/// <summary>What helps to fill a position and to plan for it.</summary>
/// <param name="IsCritical">The work stops when nobody holds it, so somebody should be ready to follow.</param>
/// <param name="LocationId">Its own place. Without one it is where its unit is.</param>
/// <param name="FundedUntil">For a position that a project or a donor pays for.</param>
public sealed record PositionMore(
    PositionKind Kind = PositionKind.Regular, bool IsCritical = false, bool NeedsClearance = false, WorkPlace? WorkPlace = null, decimal? WeeklyHours = null, int? ProbationMonths = null,
    Guid? LocationId = null, Guid? CostCentreId = null, DateOnly? FundedUntil = null, string? Description = null, string? Requirements = null)
{
    public PositionMore Checked()
    {
        if (WeeklyHours is <= 0 or > 84 || ProbationMonths is < 0 or > 36)
            throw new DomainException("position.more", "Check the hours a week and the months of probation.");
        return this with { Description = Words.Optional(Description, 8000), Requirements = Words.Optional(Requirements, 4000) };
    }
}

/// <summary>What a place, a cost centre or a job family says beyond its name. An address is for places only.</summary>
public sealed record ListMore(string? Address = null, string? District = null, string? PostCode = null, string? Country = null, string? Phone = null, string? Note = null)
{
    public ListMore Checked() => new(Words.Optional(Address, 500), Words.Optional(District), Words.Optional(PostCode, 50), Words.Optional(Country), Words.Optional(Phone, 50), Words.Optional(Note, 500));
}

/// <summary>Everything about a position that can change from a date.</summary>
public sealed record PositionData(
    string Title, string? TitleBn, Guid DepartmentId, Guid GradeId, int ApprovedHeadcount, Guid? JobFamilyId, Guid? ReportsToId, bool IsActive = true, PositionMore? More = null);

/// <summary>A unit of the organisation, of any kind. Holds how it is today; <see cref="OrgVersion"/> holds every state it had or will have.</summary>
public sealed class Department : TenantEntity
{
    private Department() { }

    public Department(string code, string name, string? nameBn, Guid? parentId, UnitKind kind = UnitKind.Department)
        : this(code, new UnitData(name, nameBn, kind, parentId, null, null, null)) { }

    public Department(string code, UnitData data)
    {
        Code = code;
        Set(data);
    }

    public string Code { get; private set; } = "";
    public string Name { get; private set; } = "";

    /// <summary>The Bangla name. Without one, everybody sees the other.</summary>
    public string? NameBn { get; private set; }
    public UnitKind Kind { get; private set; }
    public Guid? ParentId { get; private set; }
    public Guid? LocationId { get; private set; }
    public Guid? CostCentreId { get; private set; }

    /// <summary>The position whose holder leads the unit.</summary>
    public Guid? HeadPositionId { get; private set; }
    public bool IsActive { get; private set; }

    public UnitData Data => new(Name, NameBn, Kind, ParentId, LocationId, CostCentreId, HeadPositionId, IsActive);

    public void Set(UnitData data) => (Name, NameBn, Kind, ParentId, LocationId, CostCentreId, HeadPositionId, IsActive) =
        (data.Name, data.NameBn, data.Kind, data.ParentId, data.LocationId, data.CostCentreId, data.HeadPositionId, data.IsActive);
}

public sealed class Grade(string code, string name, string? nameBn, int rank) : TenantEntity
{
    public string Code { get; private set; } = code;
    public string Name { get; private set; } = name;
    public string? NameBn { get; private set; } = nameBn;

    /// <summary>A higher number is a more senior grade.</summary>
    public int Rank { get; private set; } = rank;

    public void Set(string name, string? nameBn, int rank) => (Name, NameBn, Rank) = (name, nameBn, rank);
}

/// <summary>An approved seat, or several equal ones. It exists whether or not somebody holds it.</summary>
public sealed class Position : TenantEntity
{
    private Position() { }

    public Position(string code, string title, string? titleBn, Guid departmentId, Guid gradeId, int approvedHeadcount)
        : this(code, new PositionData(title, titleBn, departmentId, gradeId, approvedHeadcount, null, null)) { }

    public Position(string code, PositionData data)
    {
        Code = code;
        Set(data);
    }

    public string Code { get; private set; } = "";
    public string Title { get; private set; } = "";
    public string? TitleBn { get; private set; }
    public Guid DepartmentId { get; private set; }
    public Department Department { get; private set; } = null!;
    public Guid GradeId { get; private set; }
    public Grade Grade { get; private set; } = null!;
    public int ApprovedHeadcount { get; private set; }
    public Guid? JobFamilyId { get; private set; }

    /// <summary>The position above it. A person's manager is chosen for the person; this only shows how posts are meant to report.</summary>
    public Guid? ReportsToId { get; private set; }
    public PositionMore More { get; private set; } = new();
    public bool IsActive { get; private set; }

    public PositionData Data => new(Title, TitleBn, DepartmentId, GradeId, ApprovedHeadcount, JobFamilyId, ReportsToId, IsActive, More);

    public void Set(PositionData data)
    {
        if (data.ApprovedHeadcount < 1)
            throw new DomainException("position.headcount", "Approved headcount must be at least 1.");
        (Title, TitleBn, DepartmentId, GradeId, ApprovedHeadcount, JobFamilyId, ReportsToId, IsActive) =
            (data.Title, data.TitleBn, data.DepartmentId, data.GradeId, data.ApprovedHeadcount, data.JobFamilyId, data.ReportsToId, data.IsActive);
        More = data.More ?? More;
    }
}

/// <summary>How a unit or a position is from one date on. Never edited: a change adds the next one.</summary>
public sealed class OrgVersion(Guid subjectId, DateOnly effectiveFrom, string data, string madeByName, DateTimeOffset madeAt) : TenantEntity
{
    public Guid SubjectId { get; private set; } = subjectId;
    public DateOnly EffectiveFrom { get; private set; } = effectiveFrom;

    /// <summary>The whole <see cref="UnitData"/> or <see cref="PositionData"/> as JSON.</summary>
    public string Data { get; private set; } = data;
    public string MadeByName { get; private set; } = madeByName;
    public DateTimeOffset MadeAt { get; private set; } = madeAt;

    /// <summary>Empty while the date lies ahead.</summary>
    public DateTimeOffset? AppliedAt { get; private set; }

    /// <summary>Why a planned change could not be made on its day. It is tried again until it can, or is taken back.</summary>
    public string? Problem { get; private set; }

    public void Applied(DateTimeOffset now) => (AppliedAt, Problem) = (now, null);
    public void Failed(string code) => Problem = code;
}

public enum ListKind { Location, CostCentre, JobFamily }

/// <summary>One entry of a simple list that units and positions choose from.</summary>
public sealed class ListItem(ListKind kind, string code, string name, string? nameBn) : TenantEntity
{
    public ListKind Kind { get; private set; } = kind;
    public string Code { get; private set; } = code;
    public string Name { get; private set; } = name;
    public string? NameBn { get; private set; } = nameBn;
    public bool IsActive { get; private set; } = true;
    public ListMore More { get; private set; } = new();

    public void Set(string name, string? nameBn, bool isActive, ListMore? more) => (Name, NameBn, IsActive, More) = (name, nameBn, isActive, more?.Checked() ?? More);
}

/// <summary>How many people a position should have at the end of a year.</summary>
public sealed class PlanLine(int year, Guid positionId) : TenantEntity
{
    public int Year { get; private set; } = year;
    public Guid PositionId { get; private set; } = positionId;
    public int Headcount { get; private set; }
    public string? Note { get; private set; }

    public void Set(int headcount, string? note)
    {
        if (headcount is < 0 or > 100_000 || note?.Length > 200)
            throw new DomainException("plan.invalid", "Enter a number from 0 to 100,000 and a note of up to 200 characters.");
        (Headcount, Note) = (headcount, string.IsNullOrWhiteSpace(note) ? null : note.Trim());
    }
}
