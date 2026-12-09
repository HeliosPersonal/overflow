using Overflow.StatsService.Infrastructure;
using Overflow.StatsService.Tests.Infrastructure;

namespace Overflow.StatsService.Tests.Integration;

[Collection(MartenCollection.Name)]
public class StatsWriteGateTests(MartenFixture fx)
{
    [DockerFact]
    public async Task SecondAcquire_WaitsUntilFirstIsReleased()
    {
        var gate = new StatsWriteGate(fx.ConnectionString);

        var first = await gate.AcquireAsync(CancellationToken.None);
        var secondTask = gate.AcquireAsync(CancellationToken.None);

        await Task.Delay(500);
        Assert.False(secondTask.IsCompleted);

        await first.DisposeAsync();
        var second = await secondTask.WaitAsync(TimeSpan.FromSeconds(10));
        await second.DisposeAsync();
    }
}
