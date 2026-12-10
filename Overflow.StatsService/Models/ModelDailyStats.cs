using Overflow.StatsService.Features.Chat;

namespace Overflow.StatsService.Models;

/// <summary>Id = <c>modelId:yyyy-MM-dd:slot</c> (one document per 15-minute UTC slot). Histograms use <see cref="LatencyHistogram.UpperBoundsMs"/> (+ overflow bucket).</summary>
public class ModelDailyStats : ISlotted
{
    public required string Id { get; set; }
    public required string ModelId { get; set; }
    /// <summary>UTC date of the slot.</summary>
    public DateOnly Date { get; set; }
    /// <summary>15-minute slot of the UTC day, 0..95 (see <see cref="ChatStatsIds.SlotOf"/>).</summary>
    public int Slot { get; set; }

    public int Completed { get; set; }
    public int Stopped { get; set; }
    public int Failed { get; set; }

    /// <summary>
    /// Visible replies (not Failed, not an empty Stopped) - the same definition as the message totals.
    /// Null on documents written before this field existed; readers fall back to Completed + Stopped
    /// and the applier seeds it from those counters on the next write.
    /// </summary>
    public int? VisibleReplies { get; set; }

    public long PromptTokens { get; set; }
    public long CompletionTokens { get; set; }

    // Latency / TTFT are recorded for Completed replies only.
    public long LatencySumMs { get; set; }
    public int LatencyCount { get; set; }
    public long TtftSumMs { get; set; }
    public int TtftCount { get; set; }
    public int[] LatencyBuckets { get; set; } = LatencyHistogram.Empty();
    public int[] TtftBuckets { get; set; } = LatencyHistogram.Empty();

    // Net rating counters for this *rating day*; may be negative on a single day (see plan decision A3).
    public int Up { get; set; }
    public int Down { get; set; }
}
