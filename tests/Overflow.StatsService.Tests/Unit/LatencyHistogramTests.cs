using Overflow.StatsService.Features.Chat;

namespace Overflow.StatsService.Tests.Unit;

public class LatencyHistogramTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(250, 0)]
    [InlineData(251, 1)]
    [InlineData(1_000, 2)]
    [InlineData(1_200, 3)]
    [InlineData(300_000, 10)]
    [InlineData(300_001, 11)]
    public void BucketFor_UsesInclusiveUpperBounds(int ms, int expected) =>
        Assert.Equal(expected, LatencyHistogram.BucketFor(ms));

    [Fact]
    public void Empty_HasOneBucketMoreThanBounds() =>
        Assert.Equal(LatencyHistogram.UpperBoundsMs.Length + 1, LatencyHistogram.Empty().Length);

    [Fact]
    public void Percentile_OfEmptyHistogram_IsNull() =>
        Assert.Null(LatencyHistogram.Percentile(LatencyHistogram.Empty(), 0.5));

    [Fact]
    public void Percentile_InterpolatesInsideSingleBucket()
    {
        var counts = LatencyHistogram.Empty();
        counts[2] = 10; // (500, 1000]

        Assert.Equal(750d, LatencyHistogram.Percentile(counts, 0.5));   // target rank 5 of 10
        Assert.Equal(1_000d, LatencyHistogram.Percentile(counts, 0.95)); // target rank 10 of 10
    }

    [Fact]
    public void Percentile_AcrossTwoBuckets()
    {
        var counts = LatencyHistogram.Empty();
        counts[0] = 50; // (0, 250]
        counts[3] = 50; // (1000, 2000]

        Assert.Equal(250d, LatencyHistogram.Percentile(counts, 0.5));
        Assert.Equal(1_900d, LatencyHistogram.Percentile(counts, 0.95)); // rank 95: 45th of 50 in bucket 3
    }

    [Fact]
    public void Percentile_InOverflowBucket_ReturnsItsLowerBound()
    {
        var counts = LatencyHistogram.Empty();
        counts[^1] = 5;

        Assert.Equal(300_000d, LatencyHistogram.Percentile(counts, 0.5));
    }

    [Fact]
    public void Merge_SumsBucketwise_AndToleratesShorterArrays()
    {
        var a = LatencyHistogram.Empty();
        a[1] = 2;
        var b = new[] { 1, 3 };

        var merged = LatencyHistogram.Merge([a, b]);

        Assert.Equal(LatencyHistogram.BucketCount, merged.Length);
        Assert.Equal(1, merged[0]);
        Assert.Equal(5, merged[1]);
    }
}
