using System.Text.Json.Serialization;
using Hrms.Contracts;
using Hrms.Platform;

namespace Hrms.Payroll;

/// <param name="FromYears">From so many years of service on.</param>
/// <param name="DaysPerYear">Days of salary for each year of service, also for the years before.</param>
public sealed record BenefitStep(int FromYears, decimal DaysPerYear);

/// <summary>Who has to give notice, and pays for the days that are missing.</summary>
public enum NoticeSide { Nobody, Employee, Company }

/// <param name="ReasonCode">The reason of the separation, from the list of the customer.</param>
/// <param name="Steps">What is paid for the years of service. Empty: nothing.</param>
/// <param name="NoticeDays">Where the contract says nothing else.</param>
/// <param name="CountsGratuity">The gratuity is paid instead, where it is more.</param>
public sealed record LeavingRule(string ReasonCode, List<BenefitStep> Steps, NoticeSide Notice, int NoticeDays, bool CountsGratuity = true);

/// <param name="HasGratuity">The company pays a gratuity by its own rules or by the law.</param>
/// <param name="RoundsUpAfterMonths">A last year of more than so many months counts as a whole one. 12: only whole years count.</param>
/// <param name="PayBase">Which salary a day for the service or the notice is worked out from.</param>
/// <param name="DueInDays">Within how many working days after the last day it must be paid.</param>
public sealed record SettlementRules(
    List<LeavingRule> Leaving, bool HasGratuity = false, int GratuityFromYears = 5, decimal GratuityDays = 30, int GratuityLongYears = 10, decimal GratuityLongDays = 45, int RoundsUpAfterMonths = 6,
    DayBase PayBase = DayBase.Basic, int DueInDays = 30)
{
    public SettlementRules Checked()
    {
        if (Leaving.Select(r => r.ReasonCode).Distinct().Count() != Leaving.Count || GratuityFromYears is < 0 or > 50 || GratuityLongYears is < 0 or > 50 || GratuityDays is < 0 or > 365 || GratuityLongDays is < 0 or > 365
            || RoundsUpAfterMonths is < 0 or > 12 || DueInDays is < 1 or > 365 || !Enum.IsDefined(PayBase)
            || Leaving.Any(r => string.IsNullOrWhiteSpace(r.ReasonCode) || !Enum.IsDefined(r.Notice) || r.NoticeDays is < 0 or > 365 || r.Steps.Count > 10
                || r.Steps.Select(s => s.FromYears).Distinct().Count() != r.Steps.Count || r.Steps.Any(s => s.FromYears is < 0 or > 50 || s.DaysPerYear is < 0 or > 365)))
            throw new DomainException("settlement.rules", "One of the numbers is outside what is possible, or a year of service is there twice.");
        return this with { Leaving = [.. Leaving.Select(r => r with { Steps = [.. r.Steps.OrderBy(s => s.FromYears)] })] };
    }
}

/// <summary>One row for each customer.</summary>
public sealed class SettlementSettings : TenantEntity
{
    private SettlementSettings() { }
    public SettlementSettings(SettlementRules data) => Data = data.Checked();

    public SettlementRules Data { get; private set; } = new([]);
    public void Set(SettlementRules data) => Data = data.Checked();
}

[JsonConverter(typeof(JsonStringEnumConverter<SettlementKind>))] // approvers read it in the stored request
public enum SettlementKind { Service, Gratuity, LeaveDays, NoticePaid, Expense, Other, NoticeMissing, OtherCut, Tax, Loan }

/// <param name="Amount">Money for the leaver is above zero, money that is kept back below.</param>
/// <param name="SourceId">The leave type, the loan, the claim or the leave entry.</param>
/// <param name="IsChanged">Somebody entered other days than the ones that were worked out.</param>
public sealed record SettlementLine(SettlementKind Kind, decimal Amount, string? Name = null, string? NameBn = null, decimal? Days = null, decimal? Rate = null, Guid? SourceId = null, bool IsChanged = false);

/// <summary>What the payroll officer adds to what was worked out.</summary>
/// <param name="ServiceDays">Instead of the days that the rules give. The same for the missing days of notice and the days of leave.</param>
public sealed record SettlementEntry(decimal? ServiceDays = null, decimal? NoticeDays = null, List<LeaveDaysEntry>? Leave = null, List<OtherEntry>? Others = null, decimal Tax = 0, string? Note = null);
public sealed record LeaveDaysEntry(Guid LeaveTypeId, decimal Days);

/// <param name="Amount">Below zero, it is kept back.</param>
public sealed record OtherEntry(string Name, decimal Amount);

public enum SettlementIssue { NoSalary, SalaryOpen, NoNotice, NoRule, OwesMore, LoanLeft, HasOpenPoints }

/// <summary>Who it is for and how it was worked out. It does not change when the person or the rules do.</summary>
/// <param name="Years">The years that count, and Months what was left over.</param>
/// <param name="NoticeNeeded">Null where nobody has to give notice.</param>
/// <param name="Fund">What lies in the provident fund, of both sides. The fund pays it, not this settlement.</param>
public sealed record SettlementSheet(
    string EmployeeNo, string Name, string Position, string Department, DateOnly HireDate, DateOnly LastDay, string? ReasonCode, int Years, int Months, decimal CountedYears, decimal Basic, decimal Gross,
    DateOnly? NoticeOn, int? NoticeNeeded, int? NoticeGiven, List<SettlementLine> Lines, List<SettlementIssue> Issues, decimal Fund, decimal LoansLeft, PayMethod Method, string? BankName, string? AccountNo, string Currency);

public enum SettlementState { Draft, Submitted, Approved, Paid }

/// <summary>What the company and somebody who leaves still owe each other, after the last salary.</summary>
[Confidential(Roles.Payroll, Roles.HrHead)]
public sealed class Settlement(Guid employmentId) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    public SettlementState State { get; internal set; }
    [Sensitive] public SettlementEntry Entry { get; internal set; } = new();
    [Sensitive] public SettlementSheet Sheet { get; internal set; } = null!;
    [Sensitive] public decimal Net { get; internal set; }
    public Guid? RequestId { get; internal set; }
    public DateOnly? PaidOn { get; internal set; }
    public byte[] RowVersion { get; private set; } = [];
}

/// <param name="Salary">The one in force on the last day.</param>
/// <param name="HasLastSalary">The payroll of the last month is approved, so that nothing of it can still change.</param>
public sealed record SettlementFacts(
    Leaver Person, Salary? Salary, Guid BasicId, PayProfile? Profile, SettingsData Settings, SettlementRules Rules, IReadOnlyList<UnusedLeave> Leave,
    IReadOnlyList<PayrollItem> Items, IReadOnlyList<LoanDue> Loans, decimal Fund, bool HasLastSalary, bool HasOpenPoints, SettlementEntry Entry);

/// <summary>Works out one final settlement. Only arithmetic: the same facts always give the same answer.</summary>
public static class SettlementCalculator
{
    /// <summary>Whole years and months between the first and the last day, both of which count.</summary>
    public static (int Years, int Months) Service(DateOnly first, DateOnly last)
    {
        var end = last.AddDays(1);
        var months = (end.Year - first.Year) * 12 + end.Month - first.Month;
        if (first.AddMonths(months) > end)
            months--;
        return months < 0 ? (0, 0) : (months / 12, months % 12);
    }

    public static SettlementSheet Calculate(SettlementFacts f)
    {
        var (p, s, r, e) = (f.Person, f.Settings, f.Rules, f.Entry);
        var (years, months) = Service(p.HireDate, p.LastDay);
        // More than so many months: a day over them is enough.
        var counted = years + (r.RoundsUpAfterMonths < 12 && p.HireDate.AddYears(years).AddMonths(r.RoundsUpAfterMonths) < p.LastDay.AddDays(1) ? 1 : 0);
        var basic = f.Salary?.Lines.Where(l => l.ComponentId == f.BasicId).Sum(l => l.Amount) ?? 0;
        var gross = f.Salary?.Lines.Sum(l => l.Amount) ?? 0;
        var day = (r.PayBase == DayBase.Basic ? basic : gross) / s.DaysInMonth;
        var leaveDay = (s.LeavePayBase == DayBase.Basic ? basic : gross) / s.DaysInMonth;
        var (lines, issues) = (new List<SettlementLine>(), new List<SettlementIssue>());
        void Days(SettlementKind kind, decimal days, decimal rate, bool isChanged, string? name = null, string? nameBn = null, Guid? source = null, int sign = 1)
        {
            if (days != 0 || isChanged)
                lines.Add(new(kind, sign * Money.Round(rate * days), name, nameBn, days, Money.Round(rate), source, isChanged));
        }

        // The years of service: the rule for the reason, or the gratuity where that is more.
        var rule = r.Leaving.FirstOrDefault(x => x.ReasonCode == p.ReasonCode);
        if (rule is null)
            issues.Add(SettlementIssue.NoRule);
        var perYear = rule?.Steps.Where(x => x.FromYears <= years).MaxBy(x => x.FromYears)?.DaysPerYear ?? 0;
        var gratuity = r.HasGratuity && rule?.CountsGratuity == true && years >= r.GratuityFromYears ? years >= r.GratuityLongYears ? r.GratuityLongDays : r.GratuityDays : 0;
        var service = Math.Max(perYear, gratuity) * counted;
        Days(gratuity > perYear ? SettlementKind.Gratuity : SettlementKind.Service, e.ServiceDays ?? service, day, e.ServiceDays is { } own && own != service);

        // The notice: who did not give all of it pays for the rest.
        var needed = rule?.Notice switch { NoticeSide.Employee => p.EmployeeNoticeDays ?? rule.NoticeDays, NoticeSide.Company => p.CompanyNoticeDays ?? rule.NoticeDays, _ => (int?)null };
        var given = p.NoticeOn is { } on ? Math.Max(0, p.LastDay.DayNumber - on.DayNumber) : (int?)null;
        if (needed > 0 && given is null && e.NoticeDays is null)
            issues.Add(SettlementIssue.NoNotice);
        if (needed is { } full)
        {
            var missing = given is { } g ? Math.Max(0, full - g) : 0;
            var isCompany = rule!.Notice == NoticeSide.Company;
            Days(isCompany ? SettlementKind.NoticePaid : SettlementKind.NoticeMissing, e.NoticeDays ?? missing, day, e.NoticeDays is { } days && days != missing, sign: isCompany ? 1 : -1);
        }

        foreach (var left in f.Leave)
        {
            var proposed = left.IsPaidOut ? left.Days : 0;
            var days = e.Leave?.FirstOrDefault(x => x.LeaveTypeId == left.LeaveTypeId)?.Days ?? proposed;
            Days(SettlementKind.LeaveDays, days, leaveDay, days != proposed, left.Name, left.NameBn, left.LeaveTypeId);
        }

        // What was approved elsewhere and came too late for the last salary.
        foreach (var item in f.Items)
        {
            if (item.Kind == PayrollItemKind.LeaveDays)
                Days(SettlementKind.LeaveDays, item.Days!.Value, leaveDay, false, source: item.Id);
            else
                lines.Add(new(SettlementKind.Expense, item.Amount!.Value, item.Note, SourceId: item.Id));
        }
        lines.AddRange((e.Others ?? []).Select(o => new SettlementLine(o.Amount > 0 ? SettlementKind.Other : SettlementKind.OtherCut, o.Amount, o.Name)));
        if (e.Tax != 0)
            lines.Add(new(SettlementKind.Tax, -e.Tax));

        // Loans come last and take no more than there is, so that what is left stays on the loan account.
        var loansLeft = 0m;
        foreach (var loan in f.Loans)
        {
            var amount = Math.Min(loan.Balance, Math.Max(0, lines.Sum(l => l.Amount)));
            if (amount > 0)
                lines.Add(new(SettlementKind.Loan, -amount, SourceId: loan.LoanId));
            loansLeft += loan.Balance - amount;
        }

        if (f.Salary is null)
            issues.Add(SettlementIssue.NoSalary);
        if (!f.HasLastSalary)
            issues.Add(SettlementIssue.SalaryOpen);
        if (lines.Sum(l => l.Amount) < 0)
            issues.Add(SettlementIssue.OwesMore);
        if (loansLeft > 0)
            issues.Add(SettlementIssue.LoanLeft);
        if (f.HasOpenPoints)
            issues.Add(SettlementIssue.HasOpenPoints);
        var d = f.Profile?.Data;
        return new(p.EmployeeNo, p.FullName, p.Position, p.Department, p.HireDate, p.LastDay, p.ReasonCode, years, months, counted, basic, gross, p.NoticeOn, needed, given, lines, issues, f.Fund, loansLeft,
            d?.Method ?? PayMethod.Cash, d?.BankName, d?.AccountNo, s.Currency);
    }
}
