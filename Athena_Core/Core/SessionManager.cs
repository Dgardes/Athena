namespace Athena_Core.Core;

/// <summary>Keeps the conversation history of the current session.</summary>
public sealed class SessionManager
{
    private const int MaxUserTurns = 10;
    private readonly List<ChatMessage> _history = [];

    public IReadOnlyList<ChatMessage> History => _history;

    /// <summary>Calls proposed in the last answer and not yet confirmed.</summary>
    public IReadOnlyList<PendingAction> Pending { get; private set; } = [];

    /// <summary>Distinguishes proposals, so that an old "yes" button cannot confirm a newer one.</summary>
    public string? PendingId { get; private set; }

    public string? Propose(IReadOnlyList<PendingAction> actions)
    {
        Pending = actions;
        PendingId = actions.Count > 0 ? Guid.NewGuid().ToString("N")[..8] : null;
        return PendingId;
    }

    /// <summary>Facts about this conversation that the history does not show, e.g. an undo.</summary>
    public List<string> Notes { get; } = [];

    private readonly List<string> _changeIds = [];

    /// <summary>Change-log entries made in this conversation and not undone, oldest first.</summary>
    public IReadOnlyList<string> ChangeIds => _changeIds;

    public void AddChange(string? changeId)
    {
        if (changeId is not null && !_changeIds.Contains(changeId))
            _changeIds.Add(changeId);
    }

    public void ForgetChange(string changeId) => _changeIds.Remove(changeId);

    public void Add(ChatMessage message) => _history.Add(message);

    public void Reset()
    {
        _history.Clear();
        Propose([]);
        Notes.Clear();
        _changeIds.Clear();
    }

    /// <summary>
    /// Drops the oldest turns. Cuts only before a user message so that
    /// a tool call is never separated from its result.
    /// </summary>
    public void Trim()
    {
        var userTurns = _history
            .Select((message, index) => (message, index))
            .Where(x => x.message.Role == ChatRole.User)
            .Select(x => x.index)
            .ToList();

        if (userTurns.Count > MaxUserTurns)
            _history.RemoveRange(0, userTurns[^MaxUserTurns]);
    }

    /// <summary>Removes everything added after the given position (failed turn).</summary>
    public void RollbackTo(int count) => _history.RemoveRange(count, _history.Count - count);
}
