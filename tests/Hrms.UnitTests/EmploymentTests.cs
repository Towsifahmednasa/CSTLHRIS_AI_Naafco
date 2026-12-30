using Hrms.Employees;
using Hrms.Platform;

namespace Hrms.UnitTests;

public class EmploymentTests
{
    private static readonly Guid First = Guid.NewGuid(), Second = Guid.NewGuid();
    private static readonly DateOnly Hired = new(2024, 2, 1), Moved = new(2027, 1, 1);

    private static Employment New() => new(new Person("A", null, null), "E-1", Hired, First, null, "NEW");

    [Fact]
    public void A_change_closes_the_old_record_the_day_before()
    {
        var employment = New();
        employment.Change(EmployeeEvent.Transfer, Second, null, Moved, "BUSINESS", Guid.NewGuid());

        Assert.Equal(new DateOnly(2026, 12, 31), employment.Assignments[0].EffectiveTo);
        Assert.Equal(First, employment.On(new(2026, 12, 31))!.PositionId);
        Assert.Equal(Second, employment.On(Moved)!.PositionId);
        Assert.Null(employment.On(Hired.AddDays(-1)));
    }

    [Theory]
    [InlineData("2024-02-01")]
    [InlineData("2023-01-01")]
    public void History_cannot_be_rewritten(string date) =>
        Assert.Throws<DomainException>(() => New().Change(EmployeeEvent.Transfer, Second, null, DateOnly.Parse(date), "BUSINESS", Guid.NewGuid()));

    [Fact]
    public void Nobody_is_their_own_manager()
    {
        var employment = New();
        Assert.Throws<DomainException>(() => employment.EnsureCanChange(EmployeeEvent.Transfer, Second, employment.Id, Moved));
    }
}
