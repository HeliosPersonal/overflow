using Overflow.StatsService.Features.Chat;

namespace Overflow.StatsService.Tests.Unit;

public class DaysWindowTests
{
    [Theory]
    [InlineData(null, 7, 30, 7)]
    [InlineData(0, 7, 30, 7)]
    [InlineData(-3, 7, 30, 7)]
    [InlineData(10, 7, 30, 10)]
    [InlineData(31, 7, 30, 30)]
    public void Clamp(int? value, int @default, int max, int expected) =>
        Assert.Equal(expected, DaysWindow.Clamp(value, @default, max));

    [Fact]
    public void Range_IsInclusiveAndEndsToday()
    {
        var (start, end) = DaysWindow.Range(new DateOnly(2031, 6, 10), 7);

        Assert.Equal(new DateOnly(2031, 6, 4), start);
        Assert.Equal(new DateOnly(2031, 6, 10), end);
    }
}
