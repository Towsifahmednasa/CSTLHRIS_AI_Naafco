using Hrms.Contracts;
using Hrms.Learning;
using Hrms.Platform;

namespace Hrms.UnitTests;

public class TrainingTests
{
    private static readonly List<int> Straight = [0, 1, 2, 3];

    private static QuestionData Question(QuestionType type, List<string>? options = null, List<List<int>>? right = null, List<string>? rows = null, List<List<string>>? words = null, bool part = false, decimal marks = 4) =>
        new QuestionData(type, "?", options ?? [], rows ?? [], right ?? [], words ?? [], marks, part, null, null, Difficulty.Easy, []).Checked();

    private static Answer Picks(params int[][] rows) => new(default, rows.Select(r => r.ToList()).ToList(), null, null);
    private static Answer Texts(params string[] texts) => new(default, null, [.. texts], null);

    [Fact]
    public void An_answer_counts_by_what_the_person_saw()
    {
        var q = Question(QuestionType.SingleChoice, ["A", "B", "C", "D"], [[2]]);
        // The right one, C, stood in the first place.
        Assert.Equal(4, Marking.Points(q, [2, 0, 1, 3], Picks([0]), 0));
        Assert.Equal(0, Marking.Points(q, Straight, Picks([0]), 0));
        Assert.Equal(-1, Marking.Points(q, Straight, Picks([0]), 25));
        Assert.Equal(0, Marking.Points(q, Straight, null, 25));
        Assert.Equal(-1, Marking.Points(q, Straight, Picks([99]), 25));
    }

    [Fact]
    public void Several_right_answers_count_as_a_whole_or_in_part()
    {
        List<string> options = ["A", "B", "C", "D"];
        var whole = Question(QuestionType.Checkboxes, options, [[0, 1]]);
        Assert.Equal((4m, 0m, 0m), (Marking.Points(whole, Straight, Picks([1, 0]), 0)!.Value, Marking.Points(whole, Straight, Picks([0]), 0)!.Value, Marking.Points(whole, Straight, Picks([0, 1, 2]), 0)!.Value));
        var part = Question(QuestionType.Checkboxes, options, [[0, 1]], part: true);
        // To tick everything must not pay.
        Assert.Equal((2m, 2m, 0m), (Marking.Points(part, Straight, Picks([0]), 0)!.Value, Marking.Points(part, Straight, Picks([0, 1, 2]), 0)!.Value, Marking.Points(part, Straight, Picks([0, 1, 2, 3]), 0)!.Value));
    }

    [Fact]
    public void Grids_pairs_and_blanks_are_marked_by_row()
    {
        var pairs = Question(QuestionType.Matching, ["Dhaka", "Delhi"], [[0], [1]], ["Bangladesh", "India"], part: true);
        Assert.Equal(4, Marking.Points(pairs, [1, 0], Picks([1], [0]), 0));
        Assert.Equal(2, Marking.Points(pairs, [1, 0], Picks([1], [1]), 0));
        Assert.Equal(2, Marking.Points(pairs, [1, 0], Picks([1]), 0));
        var blanks = Question(QuestionType.FillBlanks, rows: ["Year", "City"], words: [["1971"], ["Dhaka", "ঢাকা"]], part: true);
        Assert.Equal(4, Marking.Points(blanks, [], Texts(" ১৯৭১ ", "dhaka."), 0));
        Assert.Equal(2, Marking.Points(blanks, [], Texts("1970", "ঢাকা"), 0));
        var grid = Question(QuestionType.CheckboxGrid, ["A", "B"], [[0, 1], [1]], ["1", "2"]);
        Assert.Equal((4m, 0m), (Marking.Points(grid, Straight, Picks([0, 1], [1]), 0)!.Value, Marking.Points(grid, Straight, Picks([0, 1], [0]), 0)!.Value));
    }

    [Fact]
    public void What_somebody_wrote_waits_for_a_person()
    {
        var essay = Question(QuestionType.Paragraph);
        Assert.Null(Marking.Points(essay, [], Texts("Because"), 0));
        Assert.Equal(0, Marking.Points(essay, [], Texts("  "), 0));
        Assert.Null(Marking.Points(Question(QuestionType.ShortAnswer), [], Texts("x"), 0));
        Assert.Equal(4, Marking.Points(Question(QuestionType.ShortAnswer, words: [["Two  words"]]), [], Texts("two words"), 0));
        // Empty choices that are left over from another kind of question do not matter.
        Assert.Empty(Question(QuestionType.ShortAnswer, ["", ""], rows: [""]).Options);
        Assert.Null(Marking.Points(Question(QuestionType.FileUpload), [], new Answer(default, null, null, Guid.NewGuid()), 0));
    }

    [Theory]
    [InlineData(QuestionType.SingleChoice, 2)]
    [InlineData(QuestionType.Matching, 1)]
    [InlineData(QuestionType.TrueFalse, 0)]
    public void A_question_without_a_right_answer_is_refused(QuestionType type, int options) =>
        Assert.Throws<DomainException>(() => Question(type, Enumerable.Range(0, options).Select(i => "o" + i).ToList()));

    [Fact]
    public void Time_cannot_be_claimed_only_spent()
    {
        var now = new DateTimeOffset(2026, 12, 27, 6, 0, 0, TimeSpan.Zero);
        var video = new Item(Guid.NewGuid(), "Film", ItemKind.File, Guid.NewGuid(), null, null, 100);
        var p = new ItemProgress(default, default, video.Id);
        p.Report(video, true, 9999, 100, false, null, now);
        Assert.Equal((0, 5), (p.Seconds, p.Furthest));
        Assert.Throws<DomainException>(() => p.Report(video, true, 9999, 100, true, now, now.AddSeconds(10)));
        for (var i = 1; i <= 4; i++)
            p.Report(video, true, 15, i * 30, false, now.AddSeconds((i - 1) * 15), now.AddSeconds(i * 15));
        p.Report(video, true, 0, 100, true, now.AddSeconds(60), now.AddSeconds(60));
        Assert.NotNull(p.DoneAt);
    }

    [Fact]
    public void A_rule_finds_people_by_unit_place_grade_and_joining_day()
    {
        var (company, sales, dhaka, grade) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var units = new Dictionary<Guid, UnitChoice> { [company] = new(company, "All", null, dhaka), [sales] = new(sales, "Sales", company, dhaka) };
        var person = new EmployeeInfo(Guid.NewGuid(), "E-1", "A", new(2026, 1, 1), "", "", "", null, sales, null, grade, 5, Guid.NewGuid());
        Audience Rule(List<Guid>? unit = null, List<Guid>? grades = null, List<Guid>? places = null, List<Guid>? people = null, DateOnly? from = null, bool all = false) => new(all, unit ?? [], [], grades ?? [], places ?? [], people ?? [], from, null);
        Assert.True(Rule([company]).Includes(person, units));
        Assert.True(Rule([company], [grade], [dhaka], from: new(2026, 1, 1)).Includes(person, units));
        Assert.False(Rule([company], [Guid.NewGuid()]).Includes(person, units));
        Assert.False(Rule(all: true, from: new(2026, 1, 2)).Includes(person, units));
        Assert.False(Rule(people: [Guid.NewGuid()]).Includes(person, units));
        Assert.True(Rule([Guid.NewGuid()], people: [person.Id]).Includes(person, units));
        Assert.Throws<DomainException>(() => Rule().Checked());
    }

    [Fact]
    public void A_certificate_shows_initials_and_no_name()
    {
        var c = new Certificate(Certificate.NewNumber(), default, default, default, "Tanvir Ahmed", "Safety", null, null, default, null, CertificateState.Valid);
        Assert.Equal("T. A.", c.Initials);
        Assert.Matches("^[2-9A-Z]{4}-[2-9A-Z]{4}-[2-9A-Z]{4}$", c.Number);
    }
}
