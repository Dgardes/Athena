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
    private readonly List<ToolDefinition> _tools;
    private readonly MemorySwitch _memory;

    public Router(IEnumerable<IModule> modules, MemorySwitch memory)
    {
        _memory = memory;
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

        _tools = tools;
    }

    /// <summary>The tools offered to the model now.</summary>
    public IReadOnlyList<ToolDefinition> Tools =>
        _memory.Enabled ? _tools : _tools.Where(t => IsAvailable(_toolOwners[t.Name])).ToList();

    public string? FindModuleId(string toolName) => _toolOwners.GetValueOrDefault(toolName)?.Id;

    public string LabelOf(string toolName) => _tools.FirstOrDefault(t => t.Name == toolName)?.Label ?? toolName;

    private bool IsAvailable(IModule module) => _memory.Enabled || module is not IMemoryModule;

    public Task<ModuleResult> DispatchAsync(string toolName, JsonObject parameters, IModuleContext ctx, CancellationToken ct = default) =>
        _toolOwners.TryGetValue(toolName, out var module) && IsAvailable(module)
            ? ExecuteSafelyAsync(module, toolName, parameters, ctx, ct)
            : Task.FromResult(ModuleResult.Fail($"Невідомий інструмент: {toolName}"));

    /// <summary>See <see cref="IChangingModule.ExecuteTogetherAsync"/>.</summary>
    public async Task<ModuleResult> DispatchTogetherAsync(
        string toolName, JsonObject parameters, IReadOnlyList<PendingAction> rest, IModuleContext ctx,
        CancellationToken ct = default)
    {
        if (_toolOwners.GetValueOrDefault(toolName) is not IChangingModule module || !IsAvailable(module))
            return await DispatchAsync(toolName, parameters, ctx, ct);

        try
        {
            return await module.ExecuteTogetherAsync(toolName, parameters, rest, ctx, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ModuleResult.Fail($"Помилка інструмента {toolName}: {ex.Message}");
        }
    }

    public ActionKind? ActionKindOf(string toolName) =>
        (_toolOwners.GetValueOrDefault(toolName) as IChangingModule)?.GetActionKind(toolName);

    /// <summary>What a call that changes data would do.</summary>
    public async Task<ModuleResult> DescribeAsync(
        string toolName, JsonObject parameters, IReadOnlyList<PendingAction> earlier, CancellationToken ct = default)
    {
        try
        {
            return await ((IChangingModule)_toolOwners[toolName]).DescribeAsync(toolName, parameters, earlier, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ModuleResult.Fail($"Помилка інструмента {toolName}: {ex.Message}");
        }
    }

    public async Task<PendingAction?> SuggestAlternativeAsync(
        string toolName, JsonObject parameters, IReadOnlyList<PendingAction> others, IModuleContext ctx,
        CancellationToken ct = default)
    {
        try
        {
            return _toolOwners.GetValueOrDefault(toolName) is IChangingModule module && IsAvailable(module)
                ? await module.SuggestAlternativeAsync(toolName, parameters, others, ctx, ct)
                : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    public Task<ModuleResult> CallAsync(string moduleId, string toolName, JsonObject parameters, IModuleContext ctx, CancellationToken ct = default) =>
        _modules.TryGetValue(moduleId, out var module) && IsAvailable(module)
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
