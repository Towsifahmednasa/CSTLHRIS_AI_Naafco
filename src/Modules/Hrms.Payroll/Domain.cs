using System.Text.Json.Serialization;
using Hrms.Contracts;
using Hrms.Platform;

namespace Hrms.Payroll;

[JsonConverter(typeof(JsonStringEnumConverter<ComponentKind>))] // approvers read it in the stored request
public enum ComponentKind { Earning, Deduction, EmployerCost }

/// <summary>What the calculation uses a component for. Each use but None belongs to exactly one component.</summary>
public enum ComponentUse { None, Basic, Overtime, Absence, UnpaidLeave, LeaveDays, Arrears, Tax, Fund, EmployerFund, Loan, Expense, Benefit, EmployerBenefit, PaidBefore }

/// <param name="IsTaxable">An earning that is taxed, or a deduction that makes the taxed income smaller.</param>
/// <param name="Account">Where the general ledger books it.</param>
/// <param name="CreditAccount">Only for a cost of the employer: the account that owes it.</param>
public sealed record ComponentRules(string Name, string? NameBn, ComponentKind Kind, bool IsTaxable, string? Account, string? CreditAccount = null, bool IsActive = true);

public sealed class PayComponent : TenantEntity
{
    private PayComponent() { }

    public PayComponent(string code, ComponentUse use, ComponentRules rules)
    {
        (Code, Use) = (code, use);
        Rules = rules;
        Set(rules);
    }

    public string Code { get; private set; } = "";
    public ComponentUse Use { get; private set; }
    public ComponentRules Rules { get; private set; } = null!;

    public void Set(ComponentRules rules)
    {
        if (!Enum.IsDefined(rules.Kind) || (Use != ComponentUse.None && (rules.Kind != Rules.Kind || !rules.IsActive)))
            throw new DomainException("payroll.component", "The calculation needs this component as it is. Only its name, tax and accounts can change.");
        Rules = rules;
    }
}

public enum LineMethod { PercentOfGross, PercentOfBasic, Fixed, Rest }

/// <summary>How one part of the salary follows from the agreed gross amount. The Rest line takes what the others leave.</summary>
public sealed record StructureLine(Guid ComponentId, LineMethod Method, decimal Value);

/// <summary>A pattern for new salaries. Changing it changes no salary that was already agreed.</summary>
public sealed class PayStructure : TenantEntity
{
    private PayStructure() { }

    public PayStructure(string code, string name, string? nameBn, IReadOnlyList<StructureLine> lines, IReadOnlyDictionary<Guid, PayComponent> components)
    {
        Code = code;
        Set(name, nameBn, lines, components, true);
    }

    public string Code { get; private set; } = "";
    public string Name { get; private set; } = "";
    public string? NameBn { get; private set; }
    public List<StructureLine> Lines { get; private set; } = [];
    public bool IsActive { get; private set; } = true;

    public void Set(string name, string? nameBn, IReadOnlyList<StructureLine> lines, IReadOnlyDictionary<Guid, PayComponent> components, bool isActive)
    {
        var basic = lines.SingleOrDefault(l => components.GetValueOrDefault(l.ComponentId)?.Use == ComponentUse.Basic);
        if (basic is null || basic.Method == LineMethod.PercentOfBasic || lines.Count(l => l.Method == LineMethod.Rest) != 1
            || lines.Select(l => l.ComponentId).Distinct().Count() != lines.Count || lines.Any(l => l.Value < 0 || !Enum.IsDefined(l.Method))
            || lines.Any(l => components.GetValueOrDefault(l.ComponentId) is not { Rules.Kind: ComponentKind.Earning, Use: ComponentUse.None or ComponentUse.Basic }))
            throw new DomainException("payroll.structure", "A structure needs the basic salary, exactly one line that takes the rest, and each earning only once.");
        (Name, NameBn, Lines, IsActive) = (name, nameBn, [.. lines], isActive);
    }

    public IReadOnlyList<SalaryLine> Split(decimal gross, IReadOnlyDictionary<Guid, PayComponent> components)
    {
        var amounts = new Dictionary<Guid, decimal>();
        var basicLine = Lines.Single(l => components[l.ComponentId].Use == ComponentUse.Basic);
        decimal Of(StructureLine l, decimal basic) => l.Method switch
        {
            LineMethod.PercentOfGross => Money.Round(gross * l.Value / 100), LineMethod.PercentOfBasic => Money.Round(basic * l.Value / 100), _ => l.Value,
        };
        if (basicLine.Method != LineMethod.Rest)
            amounts[basicLine.ComponentId] = Of(basicLine, 0);
        foreach (var line in Lines.Where(l => l != basicLine && l.Method != LineMethod.Rest))
        {
            if (line.Method == LineMethod.PercentOfBasic && basicLine.Method == LineMethod.Rest)
                throw new DomainException("payroll.structure", "A part of the basic salary cannot be worked out while the basic salary takes the rest.");
            amounts[line.ComponentId] = Of(line, amounts.GetValueOrDefault(basicLine.ComponentId));
        }
        var rest = gross - amounts.Values.Sum();
        if (rest < 0)
            throw new DomainException("payroll.gross_low", "The gross salary is too small for this structure.");
        amounts[Lines.Single(l => l.Method == LineMethod.Rest).ComponentId] = rest;
        return Lines.Select(l => new SalaryLine(l.ComponentId, amounts[l.ComponentId])).ToList();
    }
}

public static class Money
{
    public static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}

/// <summary>The usual range of the gross salary in a grade.</summary>
public sealed class PayBand(Guid gradeId, decimal lowest, decimal highest) : TenantEntity
{
    public Guid GradeId { get; private set; } = gradeId;
    public decimal Lowest { get; private set; } = lowest;
    public decimal Highest { get; private set; } = highest;
}

/// <param name="IsExtra">Paid every month on top of the gross salary.</param>
public sealed record SalaryLine(Guid ComponentId, decimal Amount, bool IsExtra = false);

/// <summary>What somebody earns from a day on, until the next one begins. It is never changed: a new salary is a new row.</summary>
[Confidential(Roles.Payroll, Roles.HrHead)]
public sealed class Salary(Guid employmentId, DateOnly from, Guid structureId, decimal gross, List<SalaryLine> lines, Guid requestId, DateTimeOffset approvedAt) : TenantEntity
{
    private Salary() : this(default, default, default, 0, [], default, default) { }

    public Guid EmploymentId { get; private set; } = employmentId;
    public DateOnly From { get; private set; } = from;
    public Guid StructureId { get; private set; } = structureId;
    [Sensitive] public decimal Gross { get; private set; } = gross;
    [Sensitive] public List<SalaryLine> Lines { get; private set; } = lines;
    public Guid RequestId { get; private set; } = requestId;
    public DateTimeOffset ApprovedAt { get; private set; } = approvedAt;
}

public enum PayMethod { Bank, MobileWallet, Cash }

public enum TaxCategory { General, WomanOrSenior, DisabledOrThirdGender, FreedomFighter, NonResident }

/// <summary>A part of the net salary that goes to another account: a fixed amount, or a percentage. The first account gets the rest.</summary>
public sealed record SecondAccount(string BankName, string? Branch, string? RoutingNo, string AccountNo, string? AccountName, decimal? Amount, decimal? Percent);

/// <param name="Investment">What the employee says they invest in the tax year, besides the provident fund.</param>
/// <param name="EarlierYear">The first calendar year of the tax year that the two earlier amounts belong to.</param>
/// <param name="EarlierIncome">Taxable salary of that tax year from before this software, or from an earlier employer.</param>
public sealed record ProfileData(
    PayMethod Method, string? BankName, string? Branch, string? RoutingNo, string? AccountNo, string? TaxNo, TaxCategory TaxCategory = TaxCategory.General, bool HasDisabledChild = false,
    decimal Investment = 0, bool InFund = false, bool GetsOvertime = true, int? EarlierYear = null, decimal EarlierIncome = 0, decimal EarlierTax = 0,
    string? AccountName = null, string? SwiftCode = null, string? FundNo = null, DateOnly? FundSince = null, string? InsuranceNo = null, SecondAccount? Second = null);

[Confidential(Roles.Payroll, Roles.HrHead)]
public sealed class PayProfile(Guid employmentId) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    [Sensitive] public ProfileData Data { get; private set; } = new(PayMethod.Cash, null, null, null, null, null);

    public void Set(ProfileData data)
    {
        if (!Enum.IsDefined(data.Method) || !Enum.IsDefined(data.TaxCategory) || data.Investment < 0 || data.EarlierIncome < 0 || data.EarlierTax < 0
            || (data.EarlierYear is null && data.EarlierIncome + data.EarlierTax > 0))
            throw new DomainException("payroll.profile", "Check the amounts, and give the tax year of earlier income.");
        if (data.Method != PayMethod.Cash && (data.AccountNo is null || (data.Method == PayMethod.Bank && data.BankName is null)))
            throw new DomainException("payroll.account", "Enter the bank and the account number.");
        if (data.Second is { } second && (data.Method != PayMethod.Bank || second.BankName is null || second.AccountNo is null || second.AccountNo == data.AccountNo || (second.Amount is null) == (second.Percent is null)
            || second.Amount is <= 0 || second.Percent is <= 0 or >= 100))
            throw new DomainException("payroll.second_account", "Enter the second bank and account, and either an amount or a percentage below 100.");
        Data = data;
    }
}

public enum InputOrigin { Entered, Imported, Bonus, Extra }

/// <summary>Something for one month only: a bonus, a fine, a correction of an earlier month.</summary>
[Confidential(Roles.Payroll, Roles.HrHead)]
public sealed class PayInput(Guid employmentId, DateOnly month, Guid componentId, decimal amount, string? note, InputOrigin origin, string byName, Guid? sourceId = null) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    public DateOnly Month { get; private set; } = month;
    public Guid ComponentId { get; private set; } = componentId;
    [Sensitive] public decimal Amount { get; private set; } = amount;
    public string? Note { get; private set; } = note;
    public InputOrigin Origin { get; private set; } = origin;
    /// <summary>The payment outside of the monthly salary that it came with.</summary>
    public Guid? SourceId { get; private set; } = sourceId;
    public string ByName { get; private set; } = byName;
}

public enum DayBase { Basic, Gross }

/// <param name="DaysInMonth">By how many days a month is divided for a day of absence or leave.</param>
/// <param name="LateDaysPerAbsence">So many late days cost one day like an absence. 0: being late costs nothing.</param>
/// <param name="OvertimeHours">By how many hours the basic salary is divided for one hour.</param>
/// <param name="TaxYearStart">The first month of the tax year.</param>
/// <param name="MaxDeductionPercent">Loan installments may not take more of the salary, and a payslip that loses more is pointed out.</param>
/// <param name="BigChangePercent">A net salary that moved by more than this is pointed out.</param>
public sealed record SettingsData(
    string Currency = "BDT", int DaysInMonth = 30, DayBase AbsenceBase = DayBase.Basic, DayBase LeavePayBase = DayBase.Gross, int LateDaysPerAbsence = 0,
    decimal OvertimeHours = 208, decimal OvertimeFactor = 2, decimal FundPercent = 10, decimal EmployerFundPercent = 10, int TaxYearStart = 7, bool WithholdsTax = true,
    decimal BigChangePercent = 20, decimal MaxDeductionPercent = 50, string? NetAccount = "2100", string? CompanyBankAccount = null);

/// <summary>One row for each customer.</summary>
public sealed class PaySettings : TenantEntity
{
    public SettingsData Data { get; private set; } = new();
    public BankFormat Bank { get; private set; } = new();

    public void SetBank(BankFormat format) => Bank = format.Checked();

    public void Set(SettingsData d)
    {
        if (d.DaysInMonth is < 20 or > 31 || d.LateDaysPerAbsence is < 0 or > 31 || d.OvertimeHours is < 100 or > 400 || d.OvertimeFactor is < 1 or > 5
            || d.FundPercent is < 0 or > 50 || d.EmployerFundPercent is < 0 or > 50 || d.TaxYearStart is < 1 or > 12 || d.BigChangePercent is < 1 or > 1000 || d.MaxDeductionPercent is < 1 or > 100
            || !Enum.IsDefined(d.AbsenceBase) || !Enum.IsDefined(d.LeavePayBase) || d.Currency is not { Length: 3 })
            throw new DomainException("payroll.settings", "One of the numbers is outside what is possible.");
        Data = d;
    }

    /// <summary>The calendar year in which the tax year of this month began.</summary>
    public static int TaxYear(DateOnly month, int start) => month.Month >= start ? month.Year : month.Year - 1;
}

/// <summary>The income tax rules of one tax year. A new year gets a new row, so an old payslip can always be explained.</summary>
public sealed class TaxTable(int year, TaxRules rules) : TenantEntity
{
    private TaxTable() : this(0, null!) { }

    public int Year { get; private set; } = year;
    public TaxRules Rules { get; private set; } = rules;

    public void Set(TaxRules rules)
    {
        rules.Check();
        Rules = rules;
    }
}

public enum RunState { Draft, Submitted, Approved, Paid, Reversed }

public sealed record RunTotals(int People, decimal Gross, decimal Deductions, decimal Net, decimal EmployerCost, int Warnings, int Errors);

/// <summary>Somebody who works here but gets nothing in this run.</summary>
public sealed record LeftOut(Guid EmploymentId, string EmployeeNo, string Name);

/// <summary>The salaries of one month.</summary>
[Confidential(Roles.Payroll, Roles.HrHead)]
public sealed class PayrollRun(DateOnly month) : TenantEntity
{
    public DateOnly Month { get; private set; } = month;
    public RunState State { get; internal set; }
    public RunTotals Totals { get; internal set; } = new(0, 0, 0, 0, 0, 0, 0);
    public List<LeftOut> LeftOut { get; internal set; } = [];
    public bool HasAttendance { get; internal set; }
    public DateTimeOffset CalculatedAt { get; internal set; }

    /// <summary>The fingerprint of all results, which is what the approvers approve.</summary>
    public string Hash { get; internal set; } = "";
    public Guid? RequestId { get; internal set; }
    public Guid? ReversalId { get; internal set; }
    public DateOnly? PaidOn { get; internal set; }
    /// <summary>Whether the contributions were booked in the provident fund.</summary>
    public bool IsInFund { get; internal set; }
    public byte[] RowVersion { get; private set; } = [];
}

/// <summary>Where a line of a payslip comes from.</summary>
public enum LineSource { Salary, Time, Input, Item, Arrears, Fund, Tax, Loan, Benefit }

/// <param name="Quantity">Days or hours, when there are any.</param>
/// <param name="ForMonth">The earlier month that arrears belong to.</param>
/// <param name="SourceId">The loan, the leave entry, the claim or the membership of a benefit.</param>
public sealed record PayLine(Guid ComponentId, LineSource Source, decimal Amount, decimal? Quantity = null, DateOnly? ForMonth = null, Guid? SourceId = null, string? Note = null);

public enum IssueCode { NetNegative, NoAccount, AccountChanged, SharedAccount, BigChange, MostlyDeducted, NoTimesheet, LeaverOwes, NoTaxTable }

public sealed record PayIssue(IssueCode Code, string? Detail = null)
{
    public bool IsError => Code == IssueCode.NetNegative;
}

/// <summary>Who somebody was in that month. A payslip must not change when they move later.</summary>
public sealed record PaidPerson(string EmployeeNo, string Name, string Position, string Department, string Grade, PayMethod Method, string? BankName, string? Branch, string? RoutingNo, string? AccountNo, string? TaxNo,
    string? AccountName = null, string? SwiftCode = null, SecondAccount? Second = null)
{
    public static PaidPerson Of(EmployeeInfo p, ProfileData? d) =>
        new(p.EmployeeNo, p.FullName, p.Position, p.Department, p.Grade, d?.Method ?? PayMethod.Cash, d?.BankName, d?.Branch, d?.RoutingNo, d?.AccountNo, d?.TaxNo, d?.AccountName, d?.SwiftCode, d?.Second);
}

/// <param name="Basic">The agreed monthly basic salary, and Gross the agreed gross with the monthly extras.</param>
/// <param name="Fixed">What of the agreed salary was earned in the days worked. Arrears are measured against it.</param>
public sealed record PayFigures(decimal Basic, decimal Gross, decimal Fixed, decimal PaidDays, int MonthDays, decimal Taxable, decimal Tax, TaxWork? TaxWork);

public sealed class PayResult(Guid runId, Guid employmentId, DateOnly month, PaidPerson person, List<PayLine> lines, PayFigures figures, List<PayIssue> issues) : TenantEntity, INotAudited
{
    private PayResult() : this(default, default, default, null!, [], null!, []) { }

    public Guid RunId { get; private set; } = runId;
    public Guid EmploymentId { get; private set; } = employmentId;
    public DateOnly Month { get; private set; } = month;
    public PaidPerson Person { get; private set; } = person;
    public List<PayLine> Lines { get; private set; } = lines;
    public PayFigures Figures { get; private set; } = figures;
    public List<PayIssue> Issues { get; internal set; } = issues;
    public decimal Gross { get; init; }
    public decimal Deductions { get; init; }
    public decimal Net { get; init; }
    public decimal EmployerCost { get; init; }
}

/// <summary>Remembers what an approved run has paid, so that nothing is paid twice.</summary>
[Confidential(Roles.Payroll, Roles.HrHead)]
public sealed class PaidItem(Guid runId, Guid itemId, DateOnly month) : TenantEntity
{
    public Guid RunId { get; private set; } = runId;
    public Guid ItemId { get; private set; } = itemId;
    public DateOnly Month { get; private set; } = month;
}
