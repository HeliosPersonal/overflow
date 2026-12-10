using Overflow.Common;

namespace Overflow.UnitTests;

public class TimeZonesTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("UTC")]
    [InlineData("Europe/Kyiv")]
    [InlineData("America/Argentina/Buenos_Aires")]
    [InlineData("Asia/Kolkata")]
    public void IsValid_AcceptsEmptyAndRealZones(string? id) => Assert.True(TimeZones.IsValid(id));

    [Theory]
    [InlineData("Mars/Olympus_Mons")]
    [InlineData("../etc/passwd")]
    [InlineData("Europe/Kyiv\n")]
    [InlineData("Europe/Kyiv;drop")]
    public void IsValid_RejectsUnknownAndUnsafeIds(string id) => Assert.False(TimeZones.IsValid(id));

    [Fact]
    public void IsValid_RejectsOverlongIds() => Assert.False(TimeZones.IsValid(new string('a', 65)));

    [Fact]
    public void TryResolve_BlankMeansUtc()
    {
        Assert.True(TimeZones.TryResolve(null, out var zone));
        Assert.Equal(TimeZoneInfo.Utc, zone);
    }
}
