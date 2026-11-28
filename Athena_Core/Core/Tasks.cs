namespace Athena_Core.Core;

/// <summary>Normal is zero, so events saved before priorities existed have it.</summary>
public enum TaskPriority { Normal, Low, High }

/// <summary>How long after finishing, or after becoming overdue, an event is deleted by itself.</summary>
public enum AutoDelete { Never, Hour, Day, ThreeDays, Week }

public static class AutoDeletes
{
    public static TimeSpan? Delay(this AutoDelete choice) => choice switch
    {
        AutoDelete.Hour => TimeSpan.FromHours(1),
        AutoDelete.Day => TimeSpan.FromDays(1),
        AutoDelete.ThreeDays => TimeSpan.FromDays(3),
        AutoDelete.Week => TimeSpan.FromDays(7),
        _ => null
    };
}

/// <param name="Overdue">Events not marked done whose end has passed.</param>
/// <param name="Done">Events marked done.</param>
public sealed record TaskCleanupSettings(AutoDelete Overdue, AutoDelete Done)
{
    /// <summary>Nothing is deleted unless the user asks for it.</summary>
    public static TaskCleanupSettings Default { get; } = new(AutoDelete.Never, AutoDelete.Never);
}

public interface ITaskSettings
{
    Task<TaskCleanupSettings> GetAsync(CancellationToken ct = default);

    Task SetAsync(TaskCleanupSettings settings, CancellationToken ct = default);
}

public sealed class StoredTaskSettings(IStorageProvider storage) : ITaskSettings
{
    private const string Key = "settings/tasks";

    public async Task<TaskCleanupSettings> GetAsync(CancellationToken ct = default) =>
        await storage.GetAsync<TaskCleanupSettings>(Key, ct) ?? TaskCleanupSettings.Default;

    public Task SetAsync(TaskCleanupSettings settings, CancellationToken ct = default) =>
        storage.SetAsync(Key, settings, ct);
}

/// <summary>What the assistant needs to start the conversation about overdue tasks.</summary>
public interface ITaskBriefing
{
    /// <summary>Overdue events of high priority that are not marked done, oldest first.</summary>
    Task<IReadOnlyList<CalendarEvent>> OverdueAsync(CancellationToken ct = default);

    /// <summary>Free times to move the event to.</summary>
    Task<IReadOnlyList<DateTime>> SuggestStartsAsync(string eventId, CancellationToken ct = default);
}
