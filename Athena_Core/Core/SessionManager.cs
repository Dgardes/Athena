namespace Athena_Core.Core;

/// <summary>Keeps the conversation history of the current session.</summary>
public sealed class SessionManager
{
    private const int MaxUserTurns = 10;
    private readonly List<ChatMessage> _history = [];

    public IReadOnlyList<ChatMessage> History => _history;

    public void Add(ChatMessage message) => _history.Add(message);

    public void Reset() => _history.Clear();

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
