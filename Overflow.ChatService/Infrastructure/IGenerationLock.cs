namespace Overflow.ChatService.Infrastructure;

public interface IGenerationLock
{
    /// <summary>Returns a lease (dispose to release) or null if the user already has a generation running.</summary>
    Task<IAsyncDisposable?> TryAcquireAsync(string userId, CancellationToken ct);
}
