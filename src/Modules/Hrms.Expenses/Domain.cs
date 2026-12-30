using System.Security.Cryptography;
using Hrms.Platform;

namespace Hrms.Expenses;

/// <param name="MaxAmount">A line above it is pointed out to the approver. Null: no limit.</param>
/// <param name="ReceiptAbove">From this amount on a receipt belongs to it. Null: never.</param>
/// <param name="Account">Where the general ledger books it.</param>
/// <param name="PerKilometre">With a rate the amount is the kilometres times it, and nobody types it. For the own car or motorcycle.</param>
public sealed record ExpenseTypeRules(string Name, string? NameBn, decimal? MaxAmount, decimal? ReceiptAbove, string? Account, bool IsActive = true, decimal? PerKilometre = null);

public sealed class ExpenseType : TenantEntity
{
    private ExpenseType() { }

    public ExpenseType(string code, ExpenseTypeRules rules)
    {
        Code = code;
        Set(rules);
    }

    public string Code { get; private set; } = "";
    public ExpenseTypeRules Rules { get; private set; } = null!;

    public void Set(ExpenseTypeRules rules)
    {
        if (rules.MaxAmount <= 0 || rules.ReceiptAbove < 0 || rules.PerKilometre is <= 0 or > 100_000)
            throw new DomainException("expense.type", "An amount cannot be below zero.");
        Rules = rules;
    }
}

/// <summary>From this grade rank on, so much a day.</summary>
public sealed record RateLevel(int FromRank, decimal PerDay);

/// <param name="Levels">Empty ranks fall to the level below them.</param>
public sealed record RateRules(string Name, string? NameBn, List<RateLevel> Levels, bool IsActive = true);

/// <summary>The daily allowance for one kind of destination.</summary>
public sealed class DailyRate : TenantEntity
{
    private DailyRate() { }

    public DailyRate(string code, RateRules rules)
    {
        Code = code;
        Set(rules);
    }

    public string Code { get; private set; } = "";
    public RateRules Rules { get; private set; } = null!;

    public void Set(RateRules rules)
    {
        if (rules.Levels is not { Count: > 0 and <= 20 } || rules.Levels.Any(l => l.PerDay < 0) || rules.Levels.Select(l => l.FromRank).Distinct().Count() != rules.Levels.Count)
            throw new DomainException("expense.rate", "Give each grade rank one amount.");
        Rules = rules with { Levels = [.. rules.Levels.OrderBy(l => l.FromRank)] };
    }

    public decimal For(int rank) => Rules.Levels.LastOrDefault(l => l.FromRank <= rank)?.PerDay ?? 0;
}

/// <param name="MaxAgeDays">An older expense is pointed out.</param>
public sealed record ExpenseSettingsData(int MaxAgeDays = 60, string? AllowanceAccount = "6210", string? AdvanceAccount = "1310", string? PayableAccount = "2110", string? CardAccount = "2115");

public sealed class ExpenseSettings : TenantEntity
{
    public ExpenseSettingsData Data { get; private set; } = new();

    public void Set(ExpenseSettingsData data)
    {
        if (data.MaxAgeDays is < 1 or > 1000)
            throw new DomainException("expense.settings", "One of the numbers is outside what is possible.");
        Data = data;
    }
}

/// <summary>Whether it was returned or rejected is known by its workflow request.</summary>
public enum ExpenseState { Submitted, Approved, Cancelled }

/// <summary>One stretch of a journey.</summary>
public sealed record TripLeg(DateOnly Date, string From, string To, string By);

/// <summary>What has to be arranged for a trip, so that whoever books it need not ask.</summary>
public sealed record TripMore(
    bool IsAbroad = false, bool NeedsTicket = false, bool NeedsHotel = false, bool NeedsCar = false, bool NeedsVisa = false, bool NeedsInsurance = false, string? Meets = null, string? Project = null, string? Note = null)
{
    public TripMore Checked() => this with { Meets = Words.Optional(Meets), Project = Words.Optional(Project), Note = Words.Optional(Note, 1000) };
}

public sealed class Trip(Guid employmentId) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    public string Purpose { get; private set; } = "";
    public string Destination { get; private set; } = "";
    public DateOnly From { get; private set; }
    public DateOnly To { get; private set; }
    public List<TripLeg> Legs { get; private set; } = [];

    /// <summary>The daily allowance agreed for this trip. A later change of the rates does not touch it.</summary>
    public decimal PerDay { get; private set; }
    public Guid? RateId { get; private set; }
    public decimal Estimate { get; private set; }
    public decimal Advance { get; private set; }
    public TripMore More { get; private set; } = new();
    public DateOnly? AdvancePaidOn { get; internal set; }
    public ExpenseState State { get; internal set; }
    public Guid RequestId { get; internal set; }
    public byte[] RowVersion { get; private set; } = [];

    public int Days => To.DayNumber - From.DayNumber + 1;

    internal void Set(TripBody b, decimal perDay) => (Purpose, Destination, From, To, Legs, PerDay, RateId, Estimate, Advance, More) =
        (b.Purpose!.Trim(), b.Destination!.Trim(), b.From, b.To, b.Legs ?? [], perDay, b.RateId, b.Estimate, b.Advance, (b.More ?? new()).Checked());
}

/// <param name="Amount">In the currency of the company.</param>
/// <param name="Currency">Only when it was paid in another one, together with the amount in it and the rate.</param>
/// <param name="ChargeId">The payment by company card that this explains.</param>
/// <param name="IsPrivate">Paid by company card for oneself: no cost of the company, and the employee gives it back.</param>
public sealed record ClaimLine(DateOnly Date, Guid TypeId, decimal Amount, string? Note, Guid? ReceiptId, string? Currency = null, decimal? Foreign = null, decimal? Rate = null,
    LineMore? More = null, Guid? ChargeId = null, bool IsPrivate = false);

/// <summary>What the receipt says, for the tax office and for whoever checks it.</summary>
/// <param name="People">Who was there, for a meal with guests.</param>
public sealed record LineMore(string? Seller = null, string? SellerTaxNo = null, string? ReceiptNo = null, string? Place = null, decimal? Kilometres = null, string? People = null)
{
    public LineMore Checked() => Kilometres is < 0 or > 100_000 ? throw new DomainException("expense.kilometres", "Check the kilometres.")
        : new(Words.Optional(Seller), Words.Optional(SellerTaxNo, 50), Words.Optional(ReceiptNo, 50), Words.Optional(Place), Kilometres, Words.Optional(People, 500));
}

public sealed class Claim(Guid employmentId) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    public string Title { get; private set; } = "";
    public Guid? TripId { get; private set; }
    public List<ClaimLine> Lines { get; private set; } = [];

    /// <summary>The receipts of the lines, so that they can be looked for.</summary>
    public string ReceiptIds { get; private set; } = "";
    public decimal AllowanceDays { get; private set; }
    public decimal Allowance { get; private set; }

    /// <summary>What was paid in advance and is taken off.</summary>
    public decimal Advance { get; private set; }

    /// <summary>What the company card has paid already, with what was private.</summary>
    public decimal OnCard { get; private set; }

    /// <summary>What the employee gets. Below zero they owe the rest of the advance, or what they paid for themselves by company card.</summary>
    public decimal Payable { get; private set; }
    public ExpenseState State { get; internal set; }

    /// <summary>Set when it was paid by itself. Otherwise the next salary pays it.</summary>
    public DateOnly? PaidOn { get; internal set; }
    public Guid RequestId { get; internal set; }
    public byte[] RowVersion { get; private set; } = [];

    public decimal Total => Lines.Where(l => !l.IsPrivate).Sum(l => l.Amount) + Allowance;

    internal void Set(string title, Guid? tripId, List<ClaimLine> lines, decimal days, decimal allowance, decimal advance)
    {
        (Title, TripId, Lines, AllowanceDays, Allowance, Advance) = (title, tripId, lines, days, allowance, advance);
        OnCard = lines.Where(l => l.ChargeId != null).Sum(l => l.Amount);
        Payable = Total - advance - OnCard;
        ReceiptIds = string.Join(' ', lines.Select(l => l.ReceiptId).OfType<Guid>());
    }
}

public sealed class Receipt(Guid? employmentId, string addedBy, string fileName, string contentType, byte[] content, DateTimeOffset addedAt) : TenantEntity
{
    public const int MaxBytes = 5 * 1024 * 1024;

    public Guid? EmploymentId { get; private set; } = employmentId;
    public string AddedBy { get; private set; } = addedBy;
    public string FileName { get; private set; } = fileName;
    public string ContentType { get; private set; } = contentType;
    [Sensitive] public byte[] Content { get; private set; } = content;

    /// <summary>The same file handed in twice has the same one.</summary>
    public string Hash { get; private set; } = Convert.ToHexString(SHA256.HashData(content));
    public DateTimeOffset AddedAt { get; private set; } = addedAt;
}
