using System.Text.Json.Nodes;

namespace Athena_Core.Core;

/// <summary>
/// Offers the tools of all registered modules to the model and dispatches
/// the calls the model chose back to the owning module.
/// </summary>
public sealed class Router
{
    private readonly Dictionary<string, IModule> _modules;
    private readonly Dictionary<string, IModule> _toolOwners = new();

    public Router(IEnumerable<IModule> modules)
    {
        _modules = modules.ToDictionary(m => m.Id);
        var tools = new List<ToolDefinition>();
        foreach (var module in _modules.Values)
        {
            foreach (var tool in module.GetTools())
            {
                _toolOwners.Add(tool.Name, module);
                tools.Add(tool);
            }
        }

        Tools = tools;
    }

    public IReadOnlyList<ToolDefinition> Tools { get; }

    public string? FindModuleId(string toolName) => _toolOwners.GetValueOrDefault(toolName)?.Id;

    public string LabelOf(string toolName) => Tools.FirstOrDefault(t => t.Name == toolName)?.Label ?? toolName;

    public Task<ModuleResult> DispatchAsync(string toolName, JsonObject parameters, IModuleContext ctx, CancellationToken ct = default) =>
        _toolOwners.TryGetValue(toolName, out var module)
            ? ExecuteSafelyAsync(module, toolName, parameters, ctx, ct)
            : Task.FromResult(ModuleResult.Fail($"Невідомий інструмент: {toolName}"));

    public bool RequiresConfirmation(string toolName) =>
        _toolOwners.GetValueOrDefault(toolName) is IConfirmableModule module && module.RequiresConfirmation(toolName);

    /// <summary>What a call that requires confirmation would save.</summary>
    public async Task<ModuleResult> DescribeAsync(
        string toolName, JsonObject parameters, IReadOnlyList<PendingAction> earlier, CancellationToken ct = default)
    {
        try
        {
            return await ((IConfirmableModule)_toolOwners[toolName]).DescribeAsync(toolName, parameters, earlier, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ModuleResult.Fail($"Помилка інструмента {toolName}: {ex.Message}");
        }
    }

    public Task<ModuleResult> CallAsync(string moduleId, string toolName, JsonObject parameters, IModuleContext ctx, CancellationToken ct = default) =>
        _modules.TryGetValue(moduleId, out var module)
            ? ExecuteSafelyAsync(module, toolName, parameters, ctx, ct)
            : Task.FromResult(ModuleResult.Fail($"Модуль недоступний: {moduleId}"));

    /// <summary>A module error is reported to the model instead of breaking the conversation.</summary>
    private static async Task<ModuleResult> ExecuteSafelyAsync(
        IModule module, string toolName, JsonObject parameters, IModuleContext ctx, CancellationToken ct)
    {
        try
        {
            return await module.ExecuteAsync(toolName, parameters, ctx, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ModuleResult.Fail($"Помилка інструмента {toolName}: {ex.Message}");
        }
    }
}
