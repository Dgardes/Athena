using System.Text.Json.Nodes;

namespace Athena_Core.Core;

public interface ILLMProvider
{
    string ProviderId { get; }

    string ModelName { get; }

    Task<LLMResponse> SendAsync(
        string systemPrompt,
        IReadOnlyList<ChatMessage> history,
        IReadOnlyList<ToolDefinition> tools,
        LLMSettings settings,
        CancellationToken ct = default);
}

public interface IMemoryService
{
    Task<MemorySnapshot> GetRelevantContextAsync(string query, CancellationToken ct = default);

    Task StoreEpisodeAsync(Episode episode, CancellationToken ct = default);
}

/// <summary>Key-value storage; keys are hierarchical, e.g. "people/42".</summary>
public interface IStorageProvider
{
    Task<T?> GetAsync<T>(string key, CancellationToken ct = default);

    Task SetAsync<T>(string key, T value, CancellationToken ct = default);

    /// <summary>All values whose key starts with the prefix and that match the predicate.</summary>
    Task<IReadOnlyList<T>> QueryAsync<T>(string keyPrefix, Func<T, bool>? predicate = null, CancellationToken ct = default);

    Task DeleteAsync(string key, CancellationToken ct = default);
}

public interface IModule
{
    string Id { get; }

    string Name { get; }

    IReadOnlyList<ToolDefinition> GetTools();

    Task<ModuleResult> ExecuteAsync(string toolName, JsonObject parameters, IModuleContext ctx, CancellationToken ct = default);
}

/// <summary>
/// A module with tools that change data. Depending on the autonomy settings the agent
/// runs such a call at once or first shows what would happen and waits for consent.
/// </summary>
public interface IChangingModule : IModule
{
    /// <summary>Null for tools that only read.</summary>
    ActionKind? GetActionKind(string toolName);

    /// <summary>
    /// Says in the user's language what the call would change, without changing anything.
    /// Fails when the call cannot be executed.
    /// </summary>
    /// <param name="earlier">
    /// Other calls waiting for confirmation together with this one; the check assumes they are done.
    /// </param>
    Task<ModuleResult> DescribeAsync(
        string toolName, JsonObject parameters, IReadOnlyList<PendingAction> earlier, CancellationToken ct = default);

    /// <summary>
    /// For a call that cannot be done (e.g. its time is busy once the other changes are done, or
    /// already past): the closest call that would work, to offer to the user instead. Null when there is none.
    /// </summary>
    Task<PendingAction?> SuggestAlternativeAsync(
        string toolName, JsonObject parameters, IReadOnlyList<PendingAction> others, IModuleContext ctx,
        CancellationToken ct = default) =>
        Task.FromResult<PendingAction?>(null);

    /// <summary>
    /// Runs one of several changes that only fit as a whole (e.g. two events swap places): the
    /// <paramref name="rest"/>, done right after it, is assumed done, as if those items were taken
    /// off and put back one by one. The agent calls it only after checking the whole set.
    /// </summary>
    Task<ModuleResult> ExecuteTogetherAsync(
        string toolName, JsonObject parameters, IReadOnlyList<PendingAction> rest, IModuleContext ctx,
        CancellationToken ct = default) =>
        ExecuteAsync(toolName, parameters, ctx, ct);
}

/// <summary>A module that belongs to long-term memory and is left out when memory is switched off.</summary>
public interface IMemoryModule : IModule;

public interface IModuleContext
{
    IMemoryService Memory { get; }

    IStorageProvider Storage { get; }

    /// <summary>Returns a failed result when the module or tool is not available.</summary>
    Task<ModuleResult> CallModuleAsync(string moduleId, string toolName, JsonObject parameters, CancellationToken ct = default);

    Task NotifyAsync(string message, CancellationToken ct = default);
}

public interface ICalendarProvider
{
    Task AddAsync(CalendarEvent calendarEvent, CancellationToken ct = default);

    /// <summary>Events overlapping [from, to), ordered by start.</summary>
    Task<IReadOnlyList<CalendarEvent>> GetAsync(DateTime from, DateTime to, CancellationToken ct = default);

    Task<bool> RemoveAsync(string eventId, CancellationToken ct = default);

    /// <summary>Replaces the event with the same id.</summary>
    Task UpdateAsync(CalendarEvent calendarEvent, CancellationToken ct = default);
}

/// <summary>Delivers notifications to the user; implemented by each client.</summary>
public interface INotificationService
{
    Task NotifyAsync(string message, CancellationToken ct = default);
}

/// <summary>A module's addition to the system prompt, e.g. the choices a tool expects.</summary>
public interface IPromptSection
{
    /// <returns>Null when there is nothing to add for this request.</returns>
    Task<string?> BuildAsync(string query, CancellationToken ct = default);
}

public interface IReminderMonitor
{
    /// <summary>Reminders that have not been delivered yet.</summary>
    Task<IReadOnlyList<Reminder>> GetActiveAsync(CancellationToken ct = default);

    /// <summary>Notifies about reminders that became due and marks them as delivered.</summary>
    Task<int> DeliverDueAsync(CancellationToken ct = default);
}
