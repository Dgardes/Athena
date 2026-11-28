namespace Athena_Core.Core;

public enum ChatEntryKind { User, Assistant, Notice }

/// <summary>One message as the user saw it.</summary>
public sealed record ChatEntry(ChatEntryKind Kind, string Text)
{
    /// <summary>Technical account of the actions; clients keep it collapsed.</summary>
    public string? Details { get; init; }

    /// <summary>Change-log entry this message can undo.</summary>
    public string? ChangeId { get; init; }

    /// <summary>Set on an error notice when the same request can safely be sent again.</summary>
    public string? RetryText { get; init; }

    /// <summary>Buttons under the message, e.g. what to do with an overdue task.</summary>
    public List<ChatChoice>? Choices { get; init; }
}

public enum ChatChoiceKind { Done, Reschedule, Delete, Ignore, MoveTo, OtherTime }

public sealed record ChatChoice(string Title, ChatChoiceKind Kind, string EventId, DateTime? Start = null);

public sealed record ChatSession(string Id, string Title, DateTimeOffset UpdatedAt, bool Pinned, List<ChatEntry> Entries);

/// <summary>Past conversations. They are not part of the assistant's change log.</summary>
public sealed class ChatSessionStore(IStorageProvider storage, TimeProvider clock)
{
    private const string Prefix = "chats/";
    private const int TitleLength = 48;

    /// <summary>Pinned first, then the most recently used.</summary>
    public async Task<IReadOnlyList<ChatSession>> ListAsync(CancellationToken ct = default) =>
        (await storage.QueryAsync<ChatSession>(Prefix, ct: ct))
            .OrderByDescending(s => s.Pinned)
            .ThenByDescending(s => s.UpdatedAt)
            .ToList();

    public Task<ChatSession?> GetAsync(string id, CancellationToken ct = default) =>
        storage.GetAsync<ChatSession>(Prefix + id, ct);

    /// <summary>Creates a session titled after its first message.</summary>
    public ChatSession Create(string firstMessage)
    {
        var title = string.Join(' ', firstMessage.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (title.Length > TitleLength)
            title = title[..TitleLength].TrimEnd() + "…";
        return new ChatSession(Guid.NewGuid().ToString("N")[..8], title, clock.GetLocalNow(), false, []);
    }

    public Task SaveAsync(ChatSession session, CancellationToken ct = default) =>
        storage.SetAsync(Prefix + session.Id, session, ct);

    public async Task SetPinnedAsync(string id, bool pinned, CancellationToken ct = default)
    {
        if (await GetAsync(id, ct) is { } session)
            await SaveAsync(session with { Pinned = pinned }, ct);
    }

    public Task DeleteAsync(string id, CancellationToken ct = default) => storage.DeleteAsync(Prefix + id, ct);

    /// <summary>What the model is told about a reopened conversation: answered questions and the answers.</summary>
    public static IEnumerable<ChatMessage> ToHistory(IEnumerable<ChatEntry> entries)
    {
        string? question = null;
        foreach (var entry in entries)
        {
            if (entry.Kind == ChatEntryKind.User)
            {
                question = entry.Text;
            }
            else if (entry.Kind == ChatEntryKind.Assistant && question is not null)
            {
                yield return new ChatMessage(ChatRole.User, question);
                yield return new ChatMessage(ChatRole.Assistant, entry.Text);
                question = null;
            }
        }
    }
}
