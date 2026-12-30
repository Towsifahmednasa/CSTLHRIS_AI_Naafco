using Hrms.Platform;

namespace Hrms.Assets;

public enum AssetState { InStock, WithPerson, InRepair, Lost, Retired }
public enum Condition { New, Good, Worn, Damaged }

/// <param name="Prefix">Begins the numbers of its things, such as LAP-0001.</param>
/// <param name="IsReturned">Comes back when the person leaves. A uniform may not.</param>
/// <param name="CanBeAsked">Employees may ask for one.</param>
/// <param name="ServiceMonths">Looked after every so many months.</param>
/// <param name="LifeMonths">After so many months the books hold no value any more.</param>
public sealed record CategoryData(string Name, string? NameBn, string Prefix, bool IsReturned, bool CanBeAsked, int? ServiceMonths, int? LifeMonths, bool IsRetired = false)
{
    public string In(bool bangla) => bangla ? NameBn ?? Name : Name;

    public CategoryData Checked() => ServiceMonths is < 1 or > 120 || LifeMonths is < 1 or > 600 || Prefix?.Trim().ToUpperInvariant() is not { Length: >= 2 and <= 6 } prefix || !prefix.All(char.IsAsciiLetterUpper)
        ? throw new DomainException("asset.category", "The letters of the number are 2 to 6 from A to Z, and months are at least 1.")
        : this with { Name = Words.Text(Name, 100), NameBn = Words.Optional(NameBn, 100), Prefix = prefix };
}

public sealed class AssetCategory(CategoryData data) : TenantEntity
{
    private AssetCategory() : this(null!) { }

    public CategoryData Data { get; internal set; } = data;
}

public sealed record AssetData(string Name, string? Serial, DateOnly? BoughtOn, decimal? Price, string? Supplier, DateOnly? WarrantyUntil, string? Place, string? Note, AssetMore? More = null);

public sealed record AssetMore(string? Maker = null, string? Model = null, string? OrderNo = null, string? InvoiceNo = null, string? CostCentre = null, DateOnly? InsuredUntil = null, string? PolicyNo = null)
{
    public AssetMore Checked() => new(Words.Optional(Maker), Words.Optional(Model), Words.Optional(OrderNo, 50), Words.Optional(InvoiceNo, 50), Words.Optional(CostCentre), InsuredUntil, Words.Optional(PolicyNo, 50));
}

/// <summary>A thing of the company that somebody may hold.</summary>
public sealed class Asset(string tag, Guid categoryId) : TenantEntity
{
    /// <summary>On the sticker.</summary>
    public string Tag { get; private set; } = tag;
    public Guid CategoryId { get; private set; } = categoryId;
    public string Name { get; private set; } = "";
    public string? Serial { get; private set; }
    public DateOnly? BoughtOn { get; private set; }
    public decimal? Price { get; private set; }
    public string? Supplier { get; private set; }
    public DateOnly? WarrantyUntil { get; private set; }
    public string? Place { get; internal set; }
    public string? Note { get; private set; }
    public AssetMore More { get; private set; } = new();
    public AssetState State { get; internal set; }

    /// <summary>Who has it now, also while it is being repaired or is lost.</summary>
    public Guid? HolderId { get; internal set; }
    public DateOnly? NextService { get; internal set; }

    /// <summary>The service that somebody was told about already.</summary>
    public DateOnly? ToldService { get; internal set; }
    public DateOnly? ToldWarranty { get; internal set; }

    /// <summary>When somebody last saw it while counting.</summary>
    public DateOnly? SeenOn { get; internal set; }
    public string? SeenBy { get; internal set; }

    public DateOnly? EndedOn { get; internal set; }
    public string? EndedWhy { get; internal set; }

    public void Set(AssetData d)
    {
        if (d.Price is < 0 or > 1_000_000_000 || d.Price != (d.Price is { } p ? Math.Round(p, 2) : null))
            throw new DomainException("asset.price", "Check the price.");
        (Name, Serial, BoughtOn, Price, Supplier, WarrantyUntil, Place, Note) =
            (Words.Text(d.Name), Words.Optional(d.Serial, 100), d.BoughtOn, d.Price, Words.Optional(d.Supplier), d.WarrantyUntil, Words.Optional(d.Place), Words.Optional(d.Note, 1000));
        More = d.More?.Checked() ?? More;
    }

    /// <summary>Loses the same each month until nothing is left.</summary>
    public decimal? BookValue(int? lifeMonths, DateOnly on)
    {
        if (Price is not { } price || BoughtOn is not { } bought || lifeMonths is not { } life)
            return Price;
        var months = Math.Max(0, (on.Year - bought.Year) * 12 + on.Month - bought.Month);
        return months >= life ? 0 : Math.Round(price * (life - months) / life, 2);
    }
}

/// <summary>From the day somebody got a thing until they gave it back.</summary>
public sealed class Handover(Guid assetId, Guid employmentId, DateOnly givenOn, string givenBy, Condition givenCondition, string? givenNote, DateOnly? dueBack) : TenantEntity
{
    public Guid AssetId { get; private set; } = assetId;
    public Guid EmploymentId { get; private set; } = employmentId;
    public DateOnly GivenOn { get; private set; } = givenOn;
    public string GivenBy { get; private set; } = givenBy;
    public Condition GivenCondition { get; private set; } = givenCondition;
    public string? GivenNote { get; private set; } = givenNote;

    /// <summary>For something that was only lent.</summary>
    public DateOnly? DueBack { get; private set; } = dueBack;

    /// <summary>When the person confirmed that they have it and will look after it.</summary>
    public DateTimeOffset? ConfirmedAt { get; internal set; }
    public DateOnly? ReturnedOn { get; internal set; }
    public string? ReturnedTo { get; internal set; }
    public Condition? ReturnedCondition { get; internal set; }
    public string? ReturnedNote { get; internal set; }
    public bool ToldDue { get; internal set; }
    public bool ToldLeaving { get; internal set; }
}

public enum ReportKind { Damage, Loss }
public enum ReportOutcome { NothingToDo, Repair, WrittenOff, Found }

/// <summary>An employee says that a thing is broken or gone.</summary>
public sealed class AssetReport(Guid assetId, Guid employmentId, ReportKind kind, DateOnly on, string text) : TenantEntity
{
    public Guid AssetId { get; private set; } = assetId;
    public Guid EmploymentId { get; private set; } = employmentId;
    public ReportKind Kind { get; private set; } = kind;
    public DateOnly On { get; private set; } = on;
    public string Text { get; private set; } = text;
    public ReportOutcome? Outcome { get; internal set; }
    public string? Answer { get; internal set; }
    public string? SettledBy { get; internal set; }
    public DateOnly? SettledOn { get; internal set; }

    /// <summary>What the employee has agreed to pay. Nothing is taken from the salary by itself.</summary>
    public decimal? ToPay { get; internal set; }
    public DateOnly? PaidOn { get; internal set; }
}

public enum ServiceKind { Service, Repair }

public sealed class ServiceVisit(Guid assetId, ServiceKind kind, DateOnly from, string? by, string text) : TenantEntity
{
    public Guid AssetId { get; private set; } = assetId;
    public ServiceKind Kind { get; private set; } = kind;
    public DateOnly From { get; private set; } = from;
    public string? By { get; private set; } = by;
    public string Text { get; private set; } = text;
    public DateOnly? To { get; internal set; }
    public decimal? Cost { get; internal set; }
    public string? Result { get; internal set; }
}

public enum WishState { Submitted, Approved, Given, Cancelled }

/// <summary>An employee asks for something to work with.</summary>
public sealed class AssetWish(Guid employmentId) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    public Guid CategoryId { get; private set; }
    public string Reason { get; private set; } = "";
    public DateOnly? NeededBy { get; private set; }
    public WishState State { get; internal set; }
    public Guid RequestId { get; internal set; }
    public Guid? AssetId { get; internal set; }

    public void Set(Guid categoryId, string? reason, DateOnly? neededBy) => (CategoryId, Reason, NeededBy) = (categoryId, Words.Text(reason, 1000), neededBy);
}

public sealed class AssetFile(Guid assetId, string name, string contentType, byte[] content) : TenantEntity, INotAudited
{
    public Guid AssetId { get; private set; } = assetId;
    public string Name { get; private set; } = name;
    public string ContentType { get; private set; } = contentType;
    public byte[] Content { get; private set; } = content;
}
