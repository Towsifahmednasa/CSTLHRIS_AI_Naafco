using Hrms.Compliance;
using Hrms.Contracts;
using Hrms.Platform;
using Hrms.Records;

namespace Hrms.UnitTests;

public class ComplianceTests
{
    private static DutyData Duty(Frequency frequency, string first) => new("Return", null, null, Area.Tax, null, frequency, DateOnly.Parse(first), Guid.NewGuid(), 7, true);
    private static string[] Days(DutyData duty, string from, string to) => duty.Days(DateOnly.Parse(from), DateOnly.Parse(to)).Select(d => d.ToString("yyyy-MM-dd")).ToArray();

    [Fact]
    public void The_end_of_a_month_stays_the_end_after_a_shorter_one()
    {
        Assert.Equal(["2027-01-31", "2027-02-28", "2027-03-31"], Days(Duty(Frequency.Monthly, "2026-10-31"), "2027-01-01", "2027-03-31"));
        Assert.Equal(["2028-02-29"], Days(Duty(Frequency.Yearly, "2024-02-29"), "2027-12-01", "2028-12-01"));
        Assert.Equal(["2026-12-30", "2027-03-30"], Days(Duty(Frequency.Quarterly, "2026-09-30"), "2026-12-01", "2027-03-31"));
        Assert.Equal(["2026-01-05"], Days(Duty(Frequency.Once, "2026-01-05"), "2026-12-27", "2027-12-27")); // late, and still to do
        Assert.Empty(Days(Duty(Frequency.HalfYearly, "2028-01-01"), "2026-12-27", "2027-12-27"));
    }

    [Fact]
    public void Every_ready_duty_can_be_taken_as_it_is()
    {
        var today = new DateOnly(2026, 12, 27);
        Assert.Equal(ReadyDuties.All.Count, ReadyDuties.All.Select(d => d.Key).Distinct().Count());
        foreach (var d in ReadyDuties.All)
        {
            var data = new DutyData(d.Title, d.TitleBn, d.About, d.Area, d.Source, d.Frequency, d.Next(today), Guid.NewGuid(), d.WarnDays, d.NeedsProof).Checked();
            Assert.InRange(data.FirstDue, today, today.AddYears(1));
            Assert.NotEmpty(d.AboutBn);
        }
        Assert.Equal(new DateOnly(2027, 1, 14), ReadyDuties.Get("tds").Next(today));
        Assert.Equal(["2027-01-20", "2027-03-20"], Days(Duty(Frequency.EveryTwoMonths, "2027-01-20"), "2026-12-27", "2027-05-01"));
    }

    [Fact]
    public void A_letter_with_other_words_no_longer_fits_its_seal()
    {
        var template = new TemplateData("Agreement", null, "I, {name}, agree.", null, false, true, null, null).Checked();
        var letter = new Letter(Guid.NewGuid(), Guid.NewGuid(), false, null, DateTimeOffset.UtcNow);
        letter.Issue("L-2026-0001", "Agreement", "I, Rahim, agree.", template, new(2026, 12, 27), "HR");
        Assert.Equal(SignatureState.Waiting, letter.Signature);
        letter.Sign("Rahim", new(2026, 12, 27, 6, 0, 0, TimeSpan.Zero));
        Assert.True(letter.IsSealIntact);
        typeof(Letter).GetProperty(nameof(Letter.Text))!.SetValue(letter, "I, Rahim, agree to everything.");
        Assert.False(letter.IsSealIntact);
        Assert.Throws<DomainException>(() => (template with { Text = "Dear {boss}" }).Checked());
    }
}
