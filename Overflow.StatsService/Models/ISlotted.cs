namespace Overflow.StatsService.Models;

/// <summary>A statistics document bucketed into a 15-minute UTC slot.</summary>
public interface ISlotted
{
    DateOnly Date { get; }
    int Slot { get; }
}
