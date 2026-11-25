namespace Athena_Core.Core;

/// <summary>"No memory" configuration used by the experiment.</summary>
public sealed class NullMemoryService : IMemoryService
{
    public Task<MemorySnapshot> GetRelevantContextAsync(string query, CancellationToken ct = default) =>
        Task.FromResult(MemorySnapshot.Empty);

    public Task StoreEpisodeAsync(Episode episode, CancellationToken ct = default) => Task.CompletedTask;
}
