namespace Overflow.IntegrationTests.Infrastructure;

public static class Eventually
{
    /// <summary>Retries <paramref name="assertion"/> until it stops throwing or the timeout elapses (then rethrows the last failure).</summary>
    public static async Task AssertAsync(Func<Task> assertion, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(30));
        while (true)
        {
            try
            {
                await assertion();
                return;
            }
            catch (Exception) when (DateTime.UtcNow < deadline)
            {
                await Task.Delay(250);
            }
        }
    }
}
