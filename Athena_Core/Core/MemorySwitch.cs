namespace Athena_Core.Core;

/// <summary>
/// Turns long-term memory off at run time, to show the difference between the configurations
/// "without memory" and "with memory". Off means: nothing is injected into the prompt, nothing
/// is remembered and the tools of memory modules are not offered.
/// </summary>
public sealed class MemorySwitch(IStorageProvider storage)
{
    private const string Key = "settings/memory";

    public bool Enabled { get; private set; } = true;

    public async Task LoadAsync(CancellationToken ct = default) =>
        Enabled = await storage.GetAsync<string>(Key, ct) != "off";

    public Task SetAsync(bool enabled, CancellationToken ct = default)
    {
        Enabled = enabled;
        return storage.SetAsync(Key, enabled ? "on" : "off", ct);
    }
}
