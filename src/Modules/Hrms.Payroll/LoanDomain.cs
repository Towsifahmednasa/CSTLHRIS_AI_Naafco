using Hrms.Platform;

namespace Hrms.Payroll;

/// <param name="MaxTimesGross">How many gross salaries can be lent. 0: the salary sets no limit.</param>
/// <param name="MaxAmount">Null: no fixed limit.</param>
/// <param name="InterestPercent">For a year, on the whole amount.</param>
/// <param name="InterestBack">Whoever pays back early does not pay the interest of the months that are left.</param>
/// <param name="OneAtATime">A new one only after the last one is paid back.</param>
public sealed record LoanRules(
    string Name, string? NameBn, decimal MaxTimesGross, decimal? MaxAmount, int MaxInstallments, int MinServiceMonths, decimal InterestPercent = 0, bool OneAtATime = true, bool IsActive = true, bool InterestBack = false);

public sealed class LoanProduct : TenantEntity
{
    private LoanProduct() { }

    public LoanProduct(string code, LoanRules rules)
    {
        Code = code;
        Set(rules);
    }

    public string Code { get; private set; } = "";
    public LoanRules Rules { get; private set; } = null!;

    public void Set(LoanRules r)
    {
        if (r.MaxTimesGross is < 0 or > 100 || r.MaxAmount <= 0 || r.MaxInstallments is < 1 or > 120 || r.MinServiceMonths is < 0 or > 240 || r.InterestPercent is < 0 or > 50)
            throw new DomainException("loan.rules", "One of the numbers is outside what is possible.");
        Rules = r;
    }
}

public enum LoanState { Requested, Approved, Running, Closed, Cancelled }

/// <summary>What was agreed. What is still owed is the sum of the entries.</summary>
[Confidential(Roles.Payroll, Roles.HrHead)]
public sealed class Loan(Guid employmentId) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    public Guid ProductId { get; private set; }
    [Sensitive] public decimal Amount { get; private set; }
    [Sensitive] public decimal Interest { get; private set; }
    public int Installments { get; private set; }
    [Sensitive] public decimal Installment { get; private set; }
    public DateOnly FirstMonth { get; private set; }
    [Sensitive] public string Reason { get; private set; } = "";
    /// <summary>A colleague who answers for it.</summary>
    public Guid? GuarantorId { get; internal set; }
    public LoanState State { get; internal set; }
    public Guid RequestId { get; internal set; }
    public byte[] RowVersion { get; private set; } = [];

    internal void Set(Guid productId, decimal amount, decimal interest, int installments, decimal installment, DateOnly firstMonth, string reason) =>
        (ProductId, Amount, Interest, Installments, Installment, FirstMonth, Reason) = (productId, amount, interest, installments, installment, firstMonth, reason);

    /// <summary>A new plan for what is left, for example to skip two months.</summary>
    internal void Replan(decimal installment, DateOnly nextMonth) => (Installment, FirstMonth) = (installment, nextMonth);
}

public enum LoanEntryKind { PaidOut, Interest, FromSalary, Repaid, SalaryReversed, InterestBack }

/// <summary>A line in the loan account. The balance is the sum of the lines; no line is ever changed.</summary>
[Confidential(Roles.Payroll, Roles.HrHead)]
public sealed class LoanEntry(Guid loanId, LoanEntryKind kind, decimal amount, DateOnly on, string byName, Guid? runId = null, string? note = null) : TenantEntity
{
    public Guid LoanId { get; private set; } = loanId;
    public LoanEntryKind Kind { get; private set; } = kind;
    [Sensitive] public decimal Amount { get; private set; } = amount;
    public DateOnly On { get; private set; } = on;
    public string ByName { get; private set; } = byName;
    public Guid? RunId { get; private set; } = runId;
    public string? Note { get; private set; } = note;
}
