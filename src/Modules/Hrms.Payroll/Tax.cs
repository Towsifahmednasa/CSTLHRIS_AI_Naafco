using Hrms.Platform;

namespace Hrms.Payroll;

/// <param name="Width">How much income the band takes. Null: all the rest.</param>
public sealed record TaxBand(decimal? Width, decimal Percent);

/// <summary>Tax on salaries as the law of Bangladesh works it out. Every number in it can be changed for each tax year.</summary>
/// <param name="FreeAmounts">Income without tax, for each category.</param>
/// <param name="Bands">What follows after the free amount.</param>
/// <param name="ExemptDivisor">One part in so many of the salary is exempt, but not more than the cap. 0: nothing is exempt.</param>
/// <param name="MinimumTax">For whoever earns more than the free amount.</param>
/// <param name="NonResidentPercent">People who do not live here pay this on everything.</param>
public sealed record TaxRules(
    Dictionary<TaxCategory, decimal> FreeAmounts, decimal ExtraForDisabledChild, List<TaxBand> Bands, int ExemptDivisor, decimal ExemptCap, decimal MinimumTax,
    decimal RebateIncomePercent, decimal RebateInvestmentPercent, decimal RebateCap, decimal NonResidentPercent)
{
    public void Check()
    {
        if (FreeAmounts is null || !FreeAmounts.ContainsKey(TaxCategory.General) || FreeAmounts.Values.Any(a => a < 0) || Bands is not { Count: > 0 and <= 20 }
            || Bands.Any(b => b.Percent is < 0 or > 100 || b.Width <= 0) || Bands.Take(Bands.Count - 1).Any(b => b.Width is null) || Bands[^1].Width is not null
            || ExemptDivisor is < 0 or > 100 || ExtraForDisabledChild < 0 || ExemptCap < 0 || MinimumTax < 0 || RebateCap < 0
            || RebateIncomePercent is < 0 or > 100 || RebateInvestmentPercent is < 0 or > 100 || NonResidentPercent is < 0 or > 100)
            throw new DomainException("payroll.tax", "Check the tax table. Only the last band has no width.");
    }
}

/// <summary>How the tax of a payslip was worked out, so that everybody can follow it.</summary>
/// <param name="Year">The first calendar year of the tax year.</param>
/// <param name="Income">Taxable salary of the whole tax year: what was paid, and what is still expected.</param>
/// <param name="Exempt">The part of it that is free by law.</param>
/// <param name="Free">The free amount of the category.</param>
/// <param name="Withheld">Tax already taken in this tax year.</param>
/// <param name="MonthsLeft">Over how many months the rest is spread, this one included.</param>
public sealed record TaxWork(int Year, decimal Income, decimal Exempt, decimal Free, decimal BeforeRebate, decimal Rebate, decimal YearTax, decimal Withheld, int MonthsLeft);

public static class IncomeTax
{
    public static TaxWork ForYear(TaxRules rules, int year, decimal income, decimal investment, TaxCategory category, bool hasDisabledChild, decimal withheld, int monthsLeft)
    {
        var exempt = rules.ExemptDivisor == 0 ? 0 : Math.Min(Money.Round(income / rules.ExemptDivisor), rules.ExemptCap);
        var taxable = Math.Max(0, income - exempt);
        if (category == TaxCategory.NonResident)
        {
            var flat = Math.Round(taxable * rules.NonResidentPercent / 100, MidpointRounding.AwayFromZero);
            return new(year, income, exempt, 0, flat, 0, flat, withheld, monthsLeft);
        }
        var free = (rules.FreeAmounts.TryGetValue(category, out var own) ? own : rules.FreeAmounts[TaxCategory.General]) + (hasDisabledChild ? rules.ExtraForDisabledChild : 0);
        var (left, tax) = (taxable - free, 0m);
        foreach (var band in rules.Bands.TakeWhile(_ => left > 0))
        {
            var part = Math.Min(left, band.Width ?? left);
            tax += part * band.Percent / 100;
            left -= part;
        }
        var rebate = new[] { taxable * rules.RebateIncomePercent / 100, investment * rules.RebateInvestmentPercent / 100, rules.RebateCap, tax }.Min();
        var due = taxable > free ? Math.Max(tax - rebate, rules.MinimumTax) : 0;
        return new(year, income, exempt, free, Money.Round(tax), Money.Round(rebate), Math.Round(due, MidpointRounding.AwayFromZero), withheld, monthsLeft);
    }
}
