using Hrms.Performance;

namespace Hrms.UnitTests;

public class PerformanceTests
{
    private static GoalData Data(decimal start, decimal target, bool lower = false) => new(Guid.NewGuid(), "Goal", null, null, null, "%", lower, start, target, 50, default);

    [Theory]
    [InlineData(0, 200, 50, false, 25)]
    [InlineData(100, 200, 150, false, 50)]
    [InlineData(100, 200, 90, false, 0)] // worse than at the start
    [InlineData(100, 200, 300, false, 200)]
    [InlineData(10, 2, 6, true, 50)]
    [InlineData(5, 5, 5, false, 100)] // to be kept as it is
    [InlineData(0, 0, 3, true, 0)]
    public void Progress_is_the_part_of_the_way(int start, int target, int actual, bool lower, int percent) => Assert.Equal(percent, Goal.ProgressOf(Data(start, target, lower), actual));

    [Fact]
    public void The_result_follows_the_weights()
    {
        var (a, b, skill) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var weights = new Dictionary<Guid, int> { [a] = 75, [b] = 25 };
        List<Mark> goals = [new(a, 4, null), new(b, 2, null)];
        ReviewText Text(List<Mark> g, List<Mark> c) => new(g, c, null, null, null);
        Assert.Equal(3.5m, Review.Work(Text(goals, []), weights, 70)); // no competencies: the goals alone
        Assert.Equal(3.35m, Review.Work(Text(goals, [new(skill, 3, null)]), weights, 70));
        Assert.Equal(3m, Review.Work(Text([], [new(skill, 3, null)]), weights, 70));
        Assert.Null(Review.Work(Text([], []), weights, 70));
    }

    [Fact]
    public void The_more_exact_need_wins()
    {
        var (skill, sales, buying, junior, senior) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        SkillNeed[] needs = [new(skill, sales, senior, 5), new(skill, null, null, 1), new(skill, null, senior, 3), new(skill, sales, null, 2)];
        Assert.Equal((5, 2, 3, 1), (SkillNeed.For(needs, sales, senior)[skill], SkillNeed.For(needs, sales, junior)[skill], SkillNeed.For(needs, buying, senior)[skill], SkillNeed.For(needs, buying, junior)[skill]));
    }
}
