using System.Text.Json.Nodes;

namespace Athena_Core.Core;

public sealed class ModuleContext(
    IMemoryService memory,
    IStorageProvider storage,
    INotificationService notifications,
    Lazy<Router> router) : IModuleContext
{
    public IMemoryService Memory => memory;

    public IStorageProvider Storage => storage;

    public Task<ModuleResult> CallModuleAsync(string moduleId, string toolName, JsonObject parameters, CancellationToken ct = default) =>
        router.Value.CallAsync(moduleId, toolName, parameters, this, ct);

    public Task NotifyAsync(string message, CancellationToken ct = default) => notifications.NotifyAsync(message, ct);
}
