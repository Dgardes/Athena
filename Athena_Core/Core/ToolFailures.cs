namespace Athena_Core.Core;

/// <summary>
/// Remembers the calls of one turn that failed, so the user hears about them even when
/// the model leaves them out or guesses. A failure is forgotten only when the same tool
/// later succeeds on the same subject (e.g. the event is created at another time).
/// </summary>
internal sealed class ToolFailures(Router router)
{
    // Arguments that name what a call is about; identifiers are not shown to the user.
    private static readonly string[] Names = ["title", "name", "query", "text"];
    private static readonly string[] Ids = ["event_id", "reminder_id"];

    private readonly List<(string Tool, string Subject, string Name, string Error)> _failed = [];

    public void Track(ToolCall call, bool success, string content)
    {
        var name = First(call, Names);
        var subject = name.Length > 0 ? name : First(call, Ids);
        _failed.RemoveAll(f => f.Tool == call.Name && f.Subject == subject);
        if (!success)
            _failed.Add((call.Name, subject, name, content));
    }

    public string? Notice() => _failed.Count == 0
        ? null
        : "Увага, не вдалося:\n" + string.Join('\n', _failed.Select(f =>
            $"• {router.LabelOf(f.Tool)}{(f.Name.Length > 0 ? $" «{f.Name}»" : "")}: {f.Error}"));

    private static string First(ToolCall call, string[] keys) =>
        keys.Select(k => call.Arguments[k]?.ToString()).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";
}
