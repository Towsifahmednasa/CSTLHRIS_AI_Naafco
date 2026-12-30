using Hrms.Recruitment;

namespace Hrms.UnitTests;

public class CvReaderTests
{
    private static readonly Candidate Person = new("Nadia Rahman", "nadia@example.com", null, DateTimeOffset.UnixEpoch);

    [Fact]
    public void The_model_never_learns_who_it_is()
    {
        var text = CvReader.HidePerson("""
            NADIA RAHMAN
            nadia@example.com, +880 1711-223344, ০১৭১১২২৩৩৪৪
            Date of Birth: 1 May 1995
            Religion : Islam
            পিতার নাম: করিম
            Sales officer, 2019 - 2023
            """, Person);
        foreach (var secret in new[] { "nadia", "rahman", "example.com", "223344", "২২৩৩৪৪", "1995", "Islam", "করিম" })
            Assert.DoesNotContain(secret, text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Sales officer, 2019 - 2023", text);
    }

    [Theory]
    [InlineData(CheckResult.Met, "sales  officer\nsince 2023", CheckResult.Met)]
    [InlineData(CheckResult.Met, "ten years as a director", CheckResult.Unknown)] // made up
    [InlineData(CheckResult.NotMet, "", CheckResult.Unknown)]
    [InlineData(CheckResult.Unknown, "Sales officer since 2023", CheckResult.Unknown)]
    public void A_claim_counts_only_with_a_quotation_that_is_really_there(CheckResult claimed, string quote, CheckResult expected)
    {
        var check = CvReader.Verify(new(claimed, quote), ["Education", "Sales officer since 2023"]);
        Assert.Equal(expected, check.Result);
        Assert.Equal(expected == CheckResult.Met, check.Evidence?.StartsWith("2: ") == true);
    }
}
