namespace Athena_Core.Core;

/// <summary>
/// Reads the user's answer to a proposal. Deliberately strict: the whole message must be
/// a known "yes" or "no", so that nothing is saved on an ambiguous reply.
/// </summary>
public static class ConfirmationReply
{
    private static readonly HashSet<string> Yes =
    [
        "так", "та", "да", "ага", "ок", "окей", "добре", "підтверджую", "зберегти", "збережи", "зберігай",
        "видали", "видаляй", "так видали", "так видаляй",
        "так збережи", "так зберегти", "так зберігай", "так підтверджую", "так будь ласка", "yes", "ok"
    ];

    private static readonly HashSet<string> No =
    [
        "ні", "нет", "no", "не треба", "не потрібно", "не зберігай", "не зберігати", "скасуй", "скасувати",
        "ні не треба", "ні не зберігай", "ні дякую"
    ];

    /// <returns>True for "yes", false for "no", null for anything else.</returns>
    public static bool? Parse(string reply)
    {
        var words = new string(reply.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var normalized = string.Join(' ', words);

        return Yes.Contains(normalized) ? true : No.Contains(normalized) ? false : null;
    }
}
