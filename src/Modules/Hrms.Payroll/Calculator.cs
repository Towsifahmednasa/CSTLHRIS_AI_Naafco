using Hrms.Contracts;

namespace Hrms.Payroll;

/// <summary>The components by what they are used for.</summary>
public sealed class Components(IReadOnlyCollection<PayComponent> all)
{
    public IReadOnlyDictionary<Guid, PayComponent> ById { get; } = all.ToDictionary(c => c.Id);
    private readonly Dictionary<ComponentUse, Guid> _byUse = all.Where(c => c.Use != ComponentUse.None).ToDictionary(c => c.Use, c => c.Id);

    public Guid For(ComponentUse use) => _byUse[use];
    public ComponentKind Kind(PayLine line) => ById[line.ComponentId].Rules.Kind;
}

/// <summary>What a loan asks for this month.</summary>
/// <param name="Due">The installment. Whoever leaves owes the whole balance.</param>
public sealed record LoanDue(Guid LoanId, decimal Due, decimal Balance);

/// <summary>A month that was paid before. The result is null when this person got nothing in it.</summary>
public sealed record PastMonth(DateOnly Month, PayResult? Result);

/// <param name="Salaries">All of them, the earliest first.</param>
/// <param name="Time">Null when attendance is not kept, or this person has no timesheet.</param>
/// <param name="Tax">Null when no tax is withheld.</param>
/// <param name="Past">The months paid before this one, up to a year back.</param>
public sealed record PayFacts(
    EmployeeInfo Person, DateOnly Month, IReadOnlyList<Salary> Salaries, PayProfile? Profile, SettingsData Settings, Components Components, TaxTable? Tax, bool HasAttendance, TimeTotals? Time,
    IReadOnlyList<PayInput> Inputs, IReadOnlyList<PayrollItem> Items, IReadOnlyList<LoanDue> Loans, IReadOnlyList<PastMonth> Past,
    IReadOnlyList<BenefitDue>? Benefits = null);

/// <summary>Works out one payslip. Only arithmetic: the same facts always give the same answer.</summary>
public static class Calculator
{
    /// <summary>What was earned of the agreed salary in a month, by component, and in how many calendar days.</summary>
    public static (Dictionary<Guid, decimal> Amounts, int Days) Earned(IReadOnlyList<Salary> salaries, DateOnly hired, DateOnly? lastDay, DateOnly month)
    {
        var end = month.AddMonths(1).AddDays(-1);
        var (first, last) = (hired > month ? hired : month, lastDay is { } l && l < end ? l : end);
        var (amounts, days) = (new Dictionary<Guid, decimal>(), 0);
        for (var i = 0; i < salaries.Count; i++)
        {
            var from = salaries[i].From > first ? salaries[i].From : first;
            var to = i + 1 < salaries.Count && salaries[i + 1].From <= last ? salaries[i + 1].From.AddDays(-1) : last;
            var part = to.DayNumber - from.DayNumber + 1;
            if (part <= 0)
                continue;
            days += part;
            foreach (var line in salaries[i].Lines)
                amounts[line.ComponentId] = amounts.GetValueOrDefault(line.ComponentId) + line.Amount * part / end.Day;
        }
        return (amounts.ToDictionary(a => a.Key, a => Money.Round(a.Value)), days);
    }

    /// <returns>Null when no salary was agreed for this month.</returns>
    public static (List<PayLine> Lines, PayFigures Figures, List<PayIssue> Issues)? Calculate(PayFacts f)
    {
        var (s, c, month) = (f.Settings, f.Components, f.Month);
        var end = month.AddMonths(1).AddDays(-1);
        var (earned, days) = Earned(f.Salaries, f.Person.HireDate, f.Person.LastDay, month);
        if (days == 0)
            return null;
        var profile = f.Profile?.Data;
        var agreed = f.Salaries.Last(x => x.From <= end);
        var basicId = c.For(ComponentUse.Basic);
        var (basic, gross) = (agreed.Lines.Where(l => l.ComponentId == basicId).Sum(l => l.Amount), agreed.Lines.Sum(l => l.Amount));
        var fixedPay = earned.Values.Sum();
        var lines = earned.Where(e => e.Value != 0).Select(e => new PayLine(e.Key, LineSource.Salary, e.Value)).ToList();
        var issues = new List<PayIssue>();
        void Add(ComponentUse use, LineSource source, decimal amount, decimal? quantity = null, DateOnly? forMonth = null, Guid? sourceId = null, string? note = null)
        {
            if (Money.Round(amount) is var rounded && rounded != 0)
                lines.Add(new(c.For(use), source, rounded, quantity, forMonth, sourceId, note));
        }

        // Time.
        if (f.Time is { } time)
        {
            var hours = Math.Round(time.OvertimeMinutes / 60m, 2);
            if (profile?.GetsOvertime != false)
                Add(ComponentUse.Overtime, LineSource.Time, basic / s.OvertimeHours * s.OvertimeFactor * hours, hours);
            var unpaid = Math.Min(gross / s.DaysInMonth * time.UnpaidLeave, fixedPay);
            Add(ComponentUse.UnpaidLeave, LineSource.Time, unpaid, time.UnpaidLeave);
            var absent = time.Absent + (s.LateDaysPerAbsence > 0 ? time.Late / s.LateDaysPerAbsence : 0);
            Add(ComponentUse.Absence, LineSource.Time, Math.Min((s.AbsenceBase == DayBase.Basic ? basic : gross) / s.DaysInMonth * absent, fixedPay - Money.Round(unpaid)), absent);
        }
        else if (f.HasAttendance)
            issues.Add(new(IssueCode.NoTimesheet));

        // One-time entries, and what was approved elsewhere.
        lines.AddRange(f.Inputs.Select(i => new PayLine(i.ComponentId, LineSource.Input, i.Amount, Note: i.Note)));
        foreach (var item in f.Items)
        {
            if (item.Kind == PayrollItemKind.LeaveDays)
                Add(ComponentUse.LeaveDays, LineSource.Item, (s.LeavePayBase == DayBase.Basic ? basic : gross) / s.DaysInMonth * item.Days!.Value, item.Days, sourceId: item.Id);
            else
                Add(ComponentUse.Expense, LineSource.Item, item.Amount!.Value, sourceId: item.Id, note: item.Note);
        }

        // A salary that was agreed later for an earlier month: the difference to what was paid then.
        foreach (var past in f.Past)
        {
            var due = Earned(f.Salaries, f.Person.HireDate, f.Person.LastDay, past.Month).Amounts.Values.Sum();
            var paid = (past.Result?.Figures.Fixed ?? 0) + f.Past.Sum(p => p.Result?.Lines.Where(l => l.Source == LineSource.Arrears && l.ForMonth == past.Month).Sum(l => l.Amount) ?? 0);
            Add(ComponentUse.Arrears, LineSource.Arrears, due - paid, forMonth: past.Month);
        }

        var fund = 0m;
        if (profile?.InFund == true)
        {
            fund = Money.Round(earned.GetValueOrDefault(basicId) * s.FundPercent / 100);
            Add(ComponentUse.Fund, LineSource.Fund, fund);
            Add(ComponentUse.EmployerFund, LineSource.Fund, earned.GetValueOrDefault(basicId) * s.EmployerFundPercent / 100);
        }

        foreach (var benefit in f.Benefits ?? [])
        {
            Add(ComponentUse.Benefit, LineSource.Benefit, benefit.Employee, sourceId: benefit.MemberId, note: benefit.Name);
            Add(ComponentUse.EmployerBenefit, LineSource.Benefit, benefit.Employer, sourceId: benefit.MemberId, note: benefit.Name);
        }

        // Tax: what the whole year will come to, less what was taken, spread over the months that are left.
        var taxable = lines.Where(l => c.ById[l.ComponentId].Rules.IsTaxable).Sum(l => c.Kind(l) == ComponentKind.Earning ? l.Amount : -l.Amount);
        TaxWork? work = null;
        if (f.Tax is { } table)
        {
            var year = PaySettings.TaxYear(month, s.TaxYearStart);
            var yearEnd = new DateOnly(year, s.TaxYearStart, 1).AddYears(1).AddDays(-1);
            var lastPaid = f.Person.LastDay is { } leaving && leaving < yearEnd ? leaving : yearEnd;
            var monthsLeft = Math.Max(1, (lastPaid.Year - month.Year) * 12 + lastPaid.Month - month.Month + 1);
            var before = f.Past.Where(p => p.Result is not null && PaySettings.TaxYear(p.Month, s.TaxYearStart) == year).Select(p => p.Result!).ToList();
            var (income, withheld) = (before.Sum(r => r.Figures.Taxable), before.Sum(r => r.Figures.Tax));
            if (profile?.EarlierYear == year)
                (income, withheld) = (income + profile.EarlierIncome, withheld + profile.EarlierTax);
            var regular = agreed.Lines.Where(l => c.ById[l.ComponentId].Rules.IsTaxable).Sum(l => l.Amount);
            var saved = before.Sum(r => r.Lines.Where(l => l.ComponentId == c.For(ComponentUse.Fund)).Sum(l => l.Amount)) + fund
                + (profile?.InFund == true ? basic * s.FundPercent / 100 * (monthsLeft - 1) : 0);
            work = IncomeTax.ForYear(table.Rules, year, Math.Max(0, income + taxable + regular * (monthsLeft - 1)), (profile?.Investment ?? 0) + saved,
                profile?.TaxCategory ?? TaxCategory.General, profile?.HasDisabledChild == true, withheld, monthsLeft);
            Add(ComponentUse.Tax, LineSource.Tax, Math.Round(Math.Max(0, work.YearTax - withheld) / monthsLeft, MidpointRounding.AwayFromZero));
            if (table.Year != year)
                issues.Add(new(IssueCode.NoTaxTable, year.ToString()));
        }

        // Loans come last and never take more than there is.
        var (paidOut, held) = Sums(lines, c);
        foreach (var loan in f.Loans)
        {
            var amount = Math.Min(loan.Due, Math.Max(0, paidOut - held));
            Add(ComponentUse.Loan, LineSource.Loan, amount, sourceId: loan.LoanId);
            held += Money.Round(amount);
            if (f.Person.LastDay <= end && amount < loan.Balance)
                issues.Add(new(IssueCode.LeaverOwes, (loan.Balance - amount).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)));
        }

        (paidOut, held) = Sums(lines, c);
        var net = paidOut - held;
        if (net < 0)
            issues.Add(new(IssueCode.NetNegative));
        // What was paid earlier in the month was not taken away.
        var earlier = lines.Where(l => c.ById[l.ComponentId].Use == ComponentUse.PaidBefore).Sum(l => l.Amount);
        if (held - earlier > (paidOut - earlier) * s.MaxDeductionPercent / 100 && held > earlier)
            issues.Add(new(IssueCode.MostlyDeducted));
        if (profile is null || (profile.Method != PayMethod.Cash && profile.AccountNo is null))
            issues.Add(new(IssueCode.NoAccount));
        if (f.Past.Select(p => p.Result).OfType<PayResult>().LastOrDefault() is { } last)
        {
            // Money that begins to go somewhere else is pointed out, because that is how salaries get stolen.
            if (Account(last.Person) != (profile?.Method ?? PayMethod.Cash, profile?.BankName, profile?.RoutingNo, profile?.AccountNo, profile?.Second))
                issues.Add(new(IssueCode.AccountChanged));
            if (last.Net > 0 && Math.Abs(net - last.Net) / last.Net * 100 is var change && change > s.BigChangePercent)
                issues.Add(new(IssueCode.BigChange, ((net - last.Net) / last.Net * 100).ToString("+0;-0", System.Globalization.CultureInfo.InvariantCulture)));
        }
        var tax = lines.Where(l => l.Source == LineSource.Tax).Sum(l => l.Amount);
        return (lines, new(basic, gross, fixedPay, days, end.Day, taxable, tax, work), issues);
    }

    public static (decimal Gross, decimal Deductions) Sums(IEnumerable<PayLine> lines, Components c)
    {
        var (gross, deductions) = (0m, 0m);
        foreach (var line in lines)
        {
            // A negative earning, such as an advance that was not used up, is shown among the earnings.
            if (c.Kind(line) == ComponentKind.Earning)
                gross += line.Amount;
            else if (c.Kind(line) == ComponentKind.Deduction)
                deductions += line.Amount;
        }
        return (gross, deductions);
    }

    private static (PayMethod, string?, string?, string?, SecondAccount?) Account(PaidPerson p) => (p.Method, p.BankName, p.RoutingNo, p.AccountNo, p.Second);
}
