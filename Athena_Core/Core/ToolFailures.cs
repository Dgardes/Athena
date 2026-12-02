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

    private readonly List<(ToolCall Call, string Subject, string Name, string Error)> _failed = [];

    /// <summary>The calls that are still failed.</summary>
    public IReadOnlyList<ToolCall> Calls => _failed.Select(f => f.Call).ToList();

    public void Track(ToolCall call, bool success, string content)
    {
        var name = First(call, Names);
        var subject = SubjectOf(call);
        _failed.RemoveAll(f => f.Call.Name == call.Name && f.Subject == subject);
        if (!success)
            _failed.Add((call, subject, name, content));
    }

    /// <summary>The user is offered something else instead, so this is not reported as a failure.</summary>
    public void Forget(ToolCall call) => _failed.RemoveAll(f => f.Call == call);

    public string? Notice() => _failed.Count == 0
        ? null
        : "Увага, не вдалося:\n" + string.Join('\n', _failed.Select(f =>
            $"• {router.LabelOf(f.Call.Name)}{(f.Name.Length > 0 ? $" «{f.Name}»" : "")}: {f.Error}"));

    /// <summary>Whether two calls of the same tool are about the same thing.</summary>
    public static bool SameSubject(ToolCall a, ToolCall b) => a.Name == b.Name && SubjectOf(a) == SubjectOf(b);

    private static string SubjectOf(ToolCall call)
    {
        var name = First(call, Names);
        return name.Length > 0 ? name : First(call, Ids);
    }

    private static string First(ToolCall call, string[] keys) =>
        keys.Select(k => call.Arguments[k]?.ToString()).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";
}
