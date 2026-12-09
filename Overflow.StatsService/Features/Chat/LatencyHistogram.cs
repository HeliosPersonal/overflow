namespace Overflow.StatsService.Features.Chat;

public static class LatencyHistogram
{
    /// <summary>Inclusive upper bounds in ms; bucket <c>i</c> holds values in <c>(bounds[i-1], bounds[i]]</c>; the last bucket is unbounded.</summary>
    public static readonly int[] UpperBoundsMs = [250, 500, 1_000, 2_000, 4_000, 8_000, 15_000, 30_000, 60_000, 120_000, 300_000];

    public static int BucketCount => UpperBoundsMs.Length + 1;

    public static int[] Empty() => new int[BucketCount];

    public static int BucketFor(int ms)
    {
        for (var i = 0; i < UpperBoundsMs.Length; i++)
        {
            if (ms <= UpperBoundsMs[i])
            {
                return i;
            }
        }

        return UpperBoundsMs.Length;
    }

    /// <summary>Bucket-wise sum. Shorter arrays are treated as zero-padded.</summary>
    public static int[] Merge(IEnumerable<int[]> histograms)
    {
        var result = Empty();
        foreach (var h in histograms)
        {
            for (var i = 0; i < Math.Min(h.Length, result.Length); i++)
            {
                result[i] += h[i];
            }
        }

        return result;
    }

    /// <summary>
    /// Approximate percentile (p in 0..1): finds the bucket containing the nearest-rank target and interpolates
    /// linearly inside it. The unbounded last bucket returns its lower bound. Null when there are no samples.
    /// </summary>
    public static double? Percentile(IReadOnlyList<int> counts, double p)
    {
        long total = 0;
        foreach (var c in counts)
        {
            total += c;
        }

        if (total == 0)
        {
            return null;
        }

        var target = Math.Max(1L, (long)Math.Ceiling(p * total));
        long cumulative = 0;
        for (var i = 0; i < counts.Count; i++)
        {
            if (counts[i] <= 0 || cumulative + counts[i] < target)
            {
                cumulative += Math.Max(0, counts[i]);
                continue;
            }

            var lower = i == 0 ? 0 : UpperBoundsMs[i - 1];
            if (i >= UpperBoundsMs.Length)
            {
                return lower;
            }

            var fraction = (double)(target - cumulative) / counts[i];
            return lower + fraction * (UpperBoundsMs[i] - lower);
        }

        return UpperBoundsMs[^1];
    }
}
