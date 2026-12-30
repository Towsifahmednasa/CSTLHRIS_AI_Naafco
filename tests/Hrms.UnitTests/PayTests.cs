using Hrms.Contracts;
using Hrms.Payroll;

namespace Hrms.UnitTests;

public class PayTests
{
    private static readonly DateOnly November = new(2026, 11, 1);

    private static readonly TaxRules Rules = new(
        new() { [TaxCategory.General] = 400_000, [TaxCategory.WomanOrSenior] = 450_000 }, 50_000,
        [new(300_000, 10), new(400_000, 15), new(500_000, 20), new(2_000_000, 25), new(null, 30)], 3, 500_000, 5_000, 3, 10, 750_000, 30);

    private static readonly Components Parts = new([.. Enum.GetValues<ComponentUse>().Where(u => u != ComponentUse.None).Select(u => Part(u.ToString(), u))
        .Append(Part("HOUSE", ComponentUse.None))]);

    private static PayComponent Part(string code, ComponentUse use) => new(code, use, new(code, null,
        use is ComponentUse.Absence or ComponentUse.UnpaidLeave or ComponentUse.Tax or ComponentUse.Fund or ComponentUse.Loan ? ComponentKind.Deduction
            : use == ComponentUse.EmployerFund ? ComponentKind.EmployerCost : ComponentKind.Earning,
        use is not (ComponentUse.Tax or ComponentUse.Fund or ComponentUse.Loan or ComponentUse.Expense), null));

    private static Guid Basic => Parts.For(ComponentUse.Basic);
    private static Guid House => Parts.ById.Values.Single(c => c.Code == "HOUSE").Id;

    /// <summary>Half of it basic.</summary>
    private static Salary Pay(string from, decimal gross) => new(default, DateOnly.Parse(from), default, gross, [new(Basic, gross / 2), new(House, gross / 2)], default, default);

    private static PayFacts Facts(params Salary[] salaries) => new(
        new(Guid.NewGuid(), "E-1", "Somebody", new(2020, 1, 1), "Officer", "Sales", "G5", null, default, null, default, 5, default), November, salaries, null, new(), Parts, null, false, null, [], [], [], []);

    private static decimal Of(PayFacts facts, ComponentUse use) => Calculator.Calculate(facts)!.Value.Lines.Where(l => l.ComponentId == Parts.For(use)).Sum(l => l.Amount);

    private static PayResult Paid(DateOnly month, PayFacts facts)
    {
        var (lines, figures, issues) = Calculator.Calculate(facts with { Month = month })!.Value;
        return new(default, default, month, new("E-1", "Somebody", "", "", "", PayMethod.Cash, null, null, null, null, null), lines, figures, issues) { Net = lines.Sum(l => l.Amount) };
    }

    /// <summary>The numbers of a worked example that a tax firm published for Bangladesh.</summary>
    [Fact]
    public void Tax_follows_the_published_example()
    {
        var work = IncomeTax.ForYear(Rules with { ExemptDivisor = 0 }, 2026, 1_475_946, 465_000, TaxCategory.WomanOrSenior, false, 0, 1);
        Assert.Equal((155_189.20m, 44_278.38m, 110_911m), (work.BeforeRebate, work.Rebate, work.YearTax));
    }

    [Theory]
    [InlineData(600_000, 0)] // a third of it is exempt, and the rest is free
    [InlineData(610_000, 5_000)] // the least that anybody pays
    [InlineData(3_000_000, 415_000)] // no more than 500,000 is exempt
    public void Tax_of_a_year(int income, int tax) =>
        Assert.Equal(tax, IncomeTax.ForYear(Rules, 2026, income, 0, TaxCategory.General, false, 0, 1).YearTax);

    [Fact]
    public void Tax_is_spread_over_the_months_that_are_left()
    {
        // November to June: eight months of 100,000. A third is exempt, so 133,333 is taxed at 10%.
        var facts = Facts(Pay("2026-11-01", 100_000)) with { Tax = new TaxTable(2026, Rules) };
        Assert.Equal(1_667, Of(facts, ComponentUse.Tax));
        // Whoever leaves in November pays for the year at once, and here there is nothing to pay.
        Assert.Equal(0, Of(facts with { Person = facts.Person with { LastDay = new(2026, 11, 30) } }, ComponentUse.Tax));
    }

    [Fact]
    public void Only_the_days_of_employment_are_paid()
    {
        var facts = Facts(Pay("2026-01-01", 30_000));
        Assert.Equal(15_000, Calculator.Calculate(facts with { Person = facts.Person with { HireDate = new(2026, 11, 16) } })!.Value.Figures.Fixed);
        Assert.Equal(10_000, Calculator.Calculate(facts with { Person = facts.Person with { LastDay = new(2026, 11, 10) } })!.Value.Figures.Fixed);
        Assert.Null(Calculator.Calculate(Facts(Pay("2026-12-01", 30_000))));
        // A raise on the 16th counts for the second half.
        Assert.Equal(45_000, Calculator.Calculate(Facts(Pay("2026-01-01", 30_000), Pay("2026-11-16", 60_000)))!.Value.Figures.Fixed);
    }

    [Fact]
    public void Time_changes_the_salary()
    {
        var facts = Facts(Pay("2026-01-01", 41_600)) with { HasAttendance = true, Time = new(1.5m, 2, 7, 90) };
        Assert.Equal(300, Of(facts, ComponentUse.Overtime)); // 20,800 / 208 × 2 × 1.5 hours
        Assert.Equal(1_386.67m, Of(facts, ComponentUse.Absence)); // two days of basic salary
        Assert.Equal(2_080, Of(facts, ComponentUse.UnpaidLeave)); // one and a half days of everything
        Assert.Equal(2_773.33m, Of(facts with { Settings = new(LateDaysPerAbsence: 3) }, ComponentUse.Absence));
        // A whole month without pay costs the salary, and not more.
        var (lines, _, _) = Calculator.Calculate(facts with { Time = new(31, 3, 0, 0) })!.Value;
        Assert.Equal(0, Calculator.Sums(lines, Parts) is var (gross, less) ? gross - less : -1);
    }

    [Fact]
    public void A_raise_for_earlier_months_is_settled_once()
    {
        var (september, october) = (new DateOnly(2026, 9, 1), new DateOnly(2026, 10, 1));
        var before = Facts(Pay("2026-01-01", 30_000));
        var after = Facts(Pay("2026-01-01", 30_000), Pay("2026-10-01", 36_000));
        List<PastMonth> past = [new(september, Paid(september, before)), new(october, Paid(october, before))];
        var line = Calculator.Calculate(after with { Past = past })!.Value.Lines.Single(l => l.Source == LineSource.Arrears);
        Assert.Equal((6_000m, october), (line.Amount, line.ForMonth));
        past.Add(new(November, Paid(November, after with { Past = [.. past] })));
        Assert.Equal(0, Of(after with { Month = new(2026, 12, 1), Past = past }, ComponentUse.Arrears));
    }

    [Fact]
    public void A_loan_never_takes_more_than_there_is()
    {
        var facts = Facts(Pay("2026-01-01", 30_000)) with { Loans = [new(Guid.NewGuid(), 25_000, 50_000), new(Guid.NewGuid(), 10_000, 10_000)] };
        Assert.Equal([25_000m, 5_000m], Calculator.Calculate(facts)!.Value.Lines.Where(l => l.Source == LineSource.Loan).Select(l => l.Amount));
        var (_, _, issues) = Calculator.Calculate(facts with { Person = facts.Person with { LastDay = new(2026, 11, 30) } })!.Value;
        Assert.Equal(2, issues.Count(i => i.Code == IssueCode.LeaverOwes));
    }

    [Fact]
    public void A_structure_always_adds_up_to_the_gross_salary()
    {
        var medical = new PayComponent("MED", ComponentUse.None, new("Medical", null, ComponentKind.Earning, true, null));
        var parts = new[] { Parts.ById[Basic], Parts.ById[House], medical }.ToDictionary(c => c.Id);
        StructureLine[] lines = [new(Basic, LineMethod.PercentOfGross, 33.33m), new(House, LineMethod.PercentOfBasic, 50), new(medical.Id, LineMethod.Rest, 0)];
        var structure = new PayStructure("S", "S", null, lines, parts);
        Assert.Equal(10_001.01m, structure.Split(10_001.01m, parts).Sum(l => l.Amount));
        Assert.Throws<Hrms.Platform.DomainException>(() => new PayStructure("S", "S", null, [.. lines[..2]], parts));
        structure.Set("S", null, [new(Basic, LineMethod.Fixed, 9_000), lines[1], lines[2]], parts, true);
        Assert.Throws<Hrms.Platform.DomainException>(() => structure.Split(10_000, parts));
    }

    private static readonly SettlementRules Leaving = new([new("RESIGNED", [new(1, 7), new(3, 15), new(10, 30)], NoticeSide.Employee, 60), new("TERMINATED", [new(1, 30)], NoticeSide.Company, 120)]);

    /// <summary>A salary of 60,000, so that a day of basic salary is 1,000.</summary>
    private static SettlementFacts Leaves(string hired, string last, string reason = "RESIGNED", string? notice = "2020-01-01") => new(
        new(default, "E-1", "Somebody", "", "", DateOnly.Parse(hired), DateOnly.Parse(last), reason, notice is null ? null : DateOnly.Parse(notice), null, null), Pay("2020-01-01", 60_000), Basic, null,
        new(), Leaving, [], [], [], 0, true, false, new());

    private static decimal Of(SettlementFacts facts, SettlementKind kind) => SettlementCalculator.Calculate(facts).Lines.Where(l => l.Kind == kind).Sum(l => l.Amount);

    [Theory]
    [InlineData("2026-01-01", "2026-12-30", 0)] // a day short of a year
    [InlineData("2026-01-01", "2026-12-31", 7_000)]
    [InlineData("2024-01-01", "2026-06-30", 14_000)] // six months are not more than six
    [InlineData("2024-01-01", "2026-07-01", 21_000)] // two years and a half, still at the rate of two
    [InlineData("2023-01-01", "2025-12-31", 45_000)]
    [InlineData("2024-02-29", "2025-02-28", 7_000)]
    public void Years_of_service_are_paid_by_the_rule_for_the_reason(string hired, string last, int amount) =>
        Assert.Equal(amount, Of(Leaves(hired, last), SettlementKind.Service));

    [Fact]
    public void A_gratuity_is_paid_instead_where_it_is_more()
    {
        var facts = Leaves("2016-01-01", "2025-12-31") with { Rules = Leaving with { HasGratuity = true } };
        Assert.Equal((0m, 450_000m), (Of(facts, SettlementKind.Service), Of(facts, SettlementKind.Gratuity)));
        // Below ten years it is thirty days, no more than for being sent away.
        facts = Leaves("2019-01-01", "2025-12-31", "TERMINATED") with { Rules = facts.Rules };
        Assert.Equal((210_000m, 0m), (Of(facts, SettlementKind.Service), Of(facts, SettlementKind.Gratuity)));
    }

    [Fact]
    public void Whoever_gives_too_little_notice_pays_for_the_rest()
    {
        Assert.Equal(-40_000, Of(Leaves("2026-01-01", "2026-12-21", notice: "2026-12-01"), SettlementKind.NoticeMissing));
        Assert.Equal(100_000, Of(Leaves("2026-01-01", "2026-12-21", "TERMINATED", "2026-12-01"), SettlementKind.NoticePaid));
        var agreed = Leaves("2026-01-01", "2026-12-21", notice: "2026-12-01");
        Assert.Equal(-10_000, Of(agreed with { Person = agreed.Person with { EmployeeNoticeDays = 30 } }, SettlementKind.NoticeMissing));
        // Nobody wrote down when it came: that is asked, not guessed.
        var unknown = SettlementCalculator.Calculate(Leaves("2026-01-01", "2026-12-21", notice: null));
        Assert.Empty(unknown.Lines);
        Assert.Contains(SettlementIssue.NoNotice, unknown.Issues);
    }

    [Fact]
    public void A_loan_takes_what_there_is_and_no_more()
    {
        var facts = Leaves("2025-01-01", "2025-12-31") with
        {
            Leave = [new(Guid.NewGuid(), "Annual", null, 5, true), new(Guid.NewGuid(), "Sick", null, 9, false)],
            Items = [new(PayrollItemKind.Expense, Guid.NewGuid(), default, null, 450, "Taxi")],
            Loans = [new(Guid.NewGuid(), 10_000, 10_000), new(Guid.NewGuid(), 10_000, 10_000)], Entry = new(Others: [new("Uniform", -1_000)], Tax: 500),
        };
        // 7,000 for the year, 10,000 for the leave, which counts from the whole salary, and 450 come in; 1,500 go out.
        var sheet = SettlementCalculator.Calculate(facts);
        Assert.Equal((0m, -15_950m, 4_050m), (sheet.Lines.Sum(l => l.Amount), Of(facts, SettlementKind.Loan), sheet.LoansLeft));
        Assert.Equal([SettlementIssue.LoanLeft], sheet.Issues);
    }
}
