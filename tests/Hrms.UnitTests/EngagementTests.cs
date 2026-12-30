using Hrms.Contracts;
using Hrms.Engagement;
using Hrms.Platform;

namespace Hrms.UnitTests;

public class EngagementTests
{
    private static readonly Audience All = new(true, [], [], [], [], [], null, null);

    private static SurveyData Survey(params AskItem[] questions) =>
        new("Pulse", null, null, null, SurveyKind.Pulse, true, [.. questions], All, new(2026, 12, 1), new(2026, 12, 20), null);

    private static AskItem Ask(string id, AskKind kind = AskKind.Scale, Theme theme = Theme.Work, bool required = false, List<AskOption>? options = null) => new(id, kind, "?", null, theme, required, options);
    private static AskAnswer Number(string id, int number) => new(id, number, null, null);
    private static SurveyReply Reply(Guid unit, params AskAnswer[] answers) => new(default, null, unit, Tenure.OneToThree, [.. answers]);

    [Fact]
    public void A_small_group_cannot_be_worked_out_from_the_others()
    {
        Assert.Equal(["A", "B"], SurveyMath.Showable(new Dictionary<string, int> { ["A"] = 9, ["B"] = 5 }, 5).Order());
        // Only C is too small, but the total less A and B would tell its answers. So B stays out too.
        Assert.Equal(["A"], SurveyMath.Showable(new Dictionary<string, int> { ["A"] = 9, ["B"] = 5, ["C"] = 2 }, 5));
        // C and D are enough together.
        Assert.Equal(["A", "B"], SurveyMath.Showable(new Dictionary<string, int> { ["A"] = 9, ["B"] = 5, ["C"] = 2, ["D"] = 3 }, 5).Order());
        Assert.Empty(SurveyMath.Showable(new Dictionary<string, int> { ["A"] = 5, ["B"] = 1 }, 5));
    }

    [Fact]
    public void Too_few_answers_show_nothing()
    {
        var replies = Enumerable.Range(1, 4).Select(n => Reply(default, Number("q", n))).ToList();
        Assert.Equal(new AskResult("q", 4, true, null, null, null, null), SurveyMath.Of(Ask("q"), replies, 5));
        Assert.Null(SurveyMath.Score(Survey(Ask("q")), replies, 5));
        Assert.Empty(SurveyMath.Themes(Survey(Ask("q")), replies, 5));
        Assert.Empty(SurveyMath.Groups(Survey(Ask("q")), replies, r => r.UnitId, 5));
    }

    [Fact]
    public void Numbers_add_up()
    {
        var scale = new[] { 1, 3, 4, 5, 5 }.Select(n => Reply(default, Number("q", n))).ToList();
        var result = SurveyMath.Of(Ask("q"), scale, 5);
        Assert.Equal((3.6m, 60, 2), (result.Average!.Value, result.Favourable!.Value, result.Counts!["5"]));
        var recommend = new[] { 10, 9, 8, 6, 0 }.Select(n => Reply(default, Number("q", n))).ToList();
        Assert.Equal(0, SurveyMath.Of(Ask("q", AskKind.Recommend), recommend, 5).Promoters);
        var yes = new[] { 1, 1, 0 }.Select(n => Reply(default, Number("q", n))).ToList();
        Assert.Equal(67, SurveyMath.Of(Ask("q", AskKind.YesNo), yes, 3).Favourable);
    }

    [Fact]
    public void A_group_is_hidden_for_a_theme_that_few_of_it_answered()
    {
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        // Everybody answers about work, but in B only one about pay.
        var replies = Enumerable.Range(0, 6).Select(_ => Reply(a, Number("w", 4), Number("p", 2)))
            .Concat(Enumerable.Range(0, 6).Select(i => i == 0 ? Reply(b, Number("w", 5), Number("p", 1)) : Reply(b, Number("w", 5)))).ToList();
        var groups = SurveyMath.Groups(Survey(Ask("w"), Ask("p", theme: Theme.Pay)), replies, r => r.UnitId, 5).ToDictionary(g => g.Group);
        Assert.Equal((4m, 5m), (groups[a].Themes[Theme.Work], groups[b].Themes[Theme.Work]));
        Assert.False(groups[b].Themes.ContainsKey(Theme.Pay));
        Assert.False(groups[a].Themes.ContainsKey(Theme.Pay)); // or the overall average would tell the one in B
    }

    [Fact]
    public void Answers_must_fit_the_questions()
    {
        var survey = Survey(Ask("s", required: true), Ask("c", AskKind.Choice, options: [new("x", "X", null), new("y", "Y", null)]), Ask("t", AskKind.Text));
        string Refused(params AskAnswer[] answers) => Assert.Throws<DomainException>(() => SurveyReply.Checked(survey, [.. answers])).Code;
        Assert.Equal("survey.missing", Refused(new AskAnswer("t", null, null, "Hello")));
        Assert.Equal("survey.answer", Refused(Number("s", 6)));
        Assert.Equal("survey.answer", Refused(Number("s", 3), new AskAnswer("c", null, ["x", "y"], null)));
        Assert.Equal("survey.answer", Refused(Number("s", 3), new AskAnswer("c", null, ["z"], null)));
        // What the survey does not ask is not kept.
        Assert.Equal(["s"], SurveyReply.Checked(survey, [Number("s", 3), Number("other", 3), new AskAnswer("t", null, null, "  ")]).Select(a => a.QuestionId));
    }

    [Fact]
    public void Lists_keep_what_was_in_use()
    {
        Listed value = new("TEAM", "Team", null);
        var settings = new EngagementSettings(new([value], [value], [value], 5, 10, true, true, 30, 14));
        var d = settings.Data;
        Assert.Throws<DomainException>(() => settings.Set(d with { Values = [new("", "New", null)] }));
        Assert.Throws<DomainException>(() => settings.Set(d with { MinimumGroup = 2 }));
        Assert.Throws<DomainException>(() => settings.Set(d with { Values = [value with { IsRetired = true }] }));
        settings.Set(d with { Values = [value with { IsRetired = true }, new("MADE-UP", "New", null)] });
        Assert.Equal("TEAM", settings.Data.Values[0].Code);
        Assert.NotEqual("MADE-UP", settings.Data.Values[1].Code);
    }

    [Fact]
    public void The_starter_questions_are_complete()
    {
        foreach (var kind in Enum.GetValues<SurveyKind>())
            Assert.All((Survey() with { Questions = StarterQuestions.For(kind) }).Checked().Questions, q => Assert.True(q.TextBn!.Length > 5 && q.Id.Length < 12));
    }
}
