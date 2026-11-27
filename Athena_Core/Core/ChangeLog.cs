using System.Text.Json;

namespace Athena_Core.Core;

/// <summary>The value of one storage key before and after; null means the key did not exist.</summary>
public sealed record KeyChange(string Key, JsonElement? Before, JsonElement? After);

/// <summary>Everything the assistant changed while handling one message.</summary>
public sealed record ChangeSet(
    string Id,
    DateTimeOffset At,
    List<string> Actions,
    List<KeyChange> Changes,
    bool Undone = false);

public sealed record UndoResult(bool Success, string Message);

/// <summary>
/// Storage decorator that remembers previous values while a recording is open, so that
/// modules need no undo code of their own. Writes made outside the recording's own
/// async flow (e.g. the reminder timer) are not recorded.
/// </summary>
public sealed class ChangeTrackingStorage(IStorageProvider inner) : IStorageProvider
{
    public sealed class Recording
    {
        internal Dictionary<string, (JsonElement? Before, JsonElement? After)> Changes { get; } = [];
    }

    private readonly AsyncLocal<Recording?> _current = new();

    /// <summary>The storage underneath; writes to it are never recorded.</summary>
    public IStorageProvider Inner => inner;

    /// <summary>Must be called from the method whose writes are to be recorded (not awaited).</summary>
    public Recording Record() => _current.Value = new Recording();

    public void StopRecording() => _current.Value = null;

    public Task<T?> GetAsync<T>(string key, CancellationToken ct = default) => inner.GetAsync<T>(key, ct);

    public Task<IReadOnlyList<T>> QueryAsync<T>(string keyPrefix, Func<T, bool>? predicate = null, CancellationToken ct = default) =>
        inner.QueryAsync(keyPrefix, predicate, ct);

    public Task SetAsync<T>(string key, T value, CancellationToken ct = default) =>
        TrackAsync(key, () => inner.SetAsync(key, value, ct), ct);

    public Task DeleteAsync(string key, CancellationToken ct = default) =>
        TrackAsync(key, () => inner.DeleteAsync(key, ct), ct);

    private async Task TrackAsync(string key, Func<Task> write, CancellationToken ct)
    {
        if (_current.Value is not { } recording)
        {
            await write();
            return;
        }

        var before = recording.Changes.TryGetValue(key, out var known)
            ? known.Before
            : await inner.GetAsync<JsonElement?>(key, ct);
        await write();
        recording.Changes[key] = (before, await inner.GetAsync<JsonElement?>(key, ct));
    }
}

/// <summary>Persistent log of the assistant's changes, with undo.</summary>
public sealed class ChangeLog(ChangeTrackingStorage storage, TimeProvider clock)
{
    private const string Prefix = "changes/";

    public ChangeTrackingStorage.Recording Begin() => storage.Record();

    /// <summary>Closes the recording and logs it.</summary>
    /// <returns>Null when no action was performed or nothing was written.</returns>
    public async Task<string?> CommitAsync(
        ChangeTrackingStorage.Recording recording, IReadOnlyList<string> actions, CancellationToken ct = default)
    {
        storage.StopRecording();
        if (actions.Count == 0 || recording.Changes.Count == 0)
            return null;

        var now = clock.GetUtcNow();
        // The key sorts in time order; the counter part keeps equal timestamps apart.
        var id = $"{now.UtcTicks:D19}-{Guid.NewGuid().ToString("N")[..6]}";
        var set = new ChangeSet(id, clock.GetLocalNow(), [.. actions],
            recording.Changes.Select(c => new KeyChange(c.Key, c.Value.Before, c.Value.After)).ToList());
        await storage.Inner.SetAsync(Prefix + id, set, ct);
        return id;
    }

    /// <summary>All logged changes, oldest first.</summary>
    public Task<IReadOnlyList<ChangeSet>> GetAllAsync(CancellationToken ct = default) =>
        storage.Inner.QueryAsync<ChangeSet>(Prefix, ct: ct);

    public async Task<UndoResult> UndoAsync(string id, CancellationToken ct = default)
    {
        var set = await storage.Inner.GetAsync<ChangeSet>(Prefix + id, ct);
        if (set is null)
            return new UndoResult(false, "Таких змін немає в журналі.");
        if (set.Undone)
            return new UndoResult(false, "Ці зміни вже скасовано.");

        // Restoring over a newer value would silently lose it.
        foreach (var change in set.Changes)
        {
            if (!Same(await storage.Inner.GetAsync<JsonElement?>(change.Key, ct), change.After))
                return new UndoResult(false, "Не вдалося скасувати: ці дані потім змінилися. Спершу скасуйте новіші зміни.");
        }

        foreach (var change in set.Changes)
        {
            if (change.Before is { } before)
                await storage.Inner.SetAsync(change.Key, before, ct);
            else
                await storage.Inner.DeleteAsync(change.Key, ct);
        }

        await storage.Inner.SetAsync(Prefix + id, set with { Undone = true }, ct);
        return new UndoResult(true, $"Скасовано:\n{string.Join('\n', set.Actions.Select(a => $"• {a}"))}");
    }

    private static bool Same(JsonElement? a, JsonElement? b) =>
        a is { } left && b is { } right ? JsonElement.DeepEquals(left, right) : a is null && b is null;
}
