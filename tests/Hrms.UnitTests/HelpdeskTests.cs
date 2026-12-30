using Hrms.Assets;
using Hrms.Contracts;
using Hrms.Helpdesk;

namespace Hrms.UnitTests;

public class HelpdeskTests
{
    // Thursday 24 December 2026. Friday is off, and Saturday is a holiday.
    private static readonly WorkClock Clock = new(new(9, 0), new(18, 0), new(new HashSet<DayOfWeek> { DayOfWeek.Friday }, new HashSet<DateOnly> { new(2026, 12, 26) }));

    private static DateTime At(int day, int hour, int minute = 0) => new(2026, 12, day, hour, minute, 0);

    [Fact]
    public void Only_hours_in_which_somebody_is_there_count()
    {
        Assert.Equal(At(24, 14), Clock.Add(At(24, 10), TimeSpan.FromHours(4)));
        Assert.Equal(At(24, 18), Clock.Add(At(24, 10), TimeSpan.FromHours(8)));
        Assert.Equal(At(27, 10), Clock.Add(At(24, 17), TimeSpan.FromHours(2))); // over the days off
        Assert.Equal(At(24, 11), Clock.Add(At(23, 20), TimeSpan.FromHours(2))); // sent in the evening
        Assert.Equal(At(27, 11), Clock.Add(At(25, 12), TimeSpan.FromHours(2))); // sent on a day off
        Assert.Equal(TimeSpan.FromHours(2), Clock.Between(At(24, 17), At(27, 10)));
        Assert.Equal(TimeSpan.Zero, Clock.Between(At(25, 9), At(26, 17)));
        Assert.Equal(TimeSpan.FromMinutes(30), Clock.Between(At(24, 10), At(24, 10, 30)));
    }

    [Fact]
    public void A_company_that_never_opens_does_not_stop_the_server() =>
        Assert.True((Clock with { Off = new(Enum.GetValues<DayOfWeek>().ToHashSet(), new HashSet<DateOnly>()) }).Add(At(24, 10), TimeSpan.FromHours(1)) > At(24, 10));

    [Fact]
    public void A_thing_loses_its_value_month_by_month()
    {
        var asset = new Asset("LAP-0001", Guid.NewGuid());
        asset.Set(new("Laptop", null, new(2025, 12, 1), 96_000, null, null, null, null));
        Assert.Equal(72_000, asset.BookValue(48, new(2026, 12, 27)));
        Assert.Equal(0, asset.BookValue(12, new(2026, 12, 27)));
        Assert.Equal(96_000, asset.BookValue(48, new(2025, 11, 1)));
        Assert.Equal(96_000, asset.BookValue(null, new(2030, 1, 1)));
    }
}
