using System.Text.RegularExpressions;
using Athena_Core.Core;
using Athena_Core.Modules.People;

namespace Athena_Experiment;

public static partial class Metrics
{
    /// <summary>
    /// A clarifying question is a sentence of the final reply that ends with "?"
    /// or asks the user for data in the imperative ("уточніть", "вкажіть"...).
    /// Polite offers of further help are not counted.
    /// </summary>
    public static int CountClarifyingQuestions(string reply) =>
        SentenceBreak().Split(reply)
            .Select(s => s.Trim().TrimEnd('*', '_', '"', '»', ')', ' '))
            .Count(s => s.Length > 0 && !Offer().IsMatch(s) && (s.EndsWith('?') || Request().IsMatch(s)));

    /// <summary>Compares the calendar and reminders before and after the run with the expected action.</summary>
    public static bool IsActionDone(
        SuccessCriteria success,
        string reply,
        IReadOnlyList<CalendarEvent> newEvents,
        IReadOnlyList<Reminder> newReminders) => success.Type switch
        {
            "eventCreated" => newEvents.Any(e => Matches(e, success)
                && (!success.RequireReminder || newReminders.Any(r => r.At < e.Start))),
            "reminderCreated" => newReminders.Any(r => InRange(r.At, success)),
            "replyContains" => success.Any!.Any(part => reply.Contains(part, StringComparison.OrdinalIgnoreCase)),
            _ => throw new InvalidOperationException($"Невідомий тип критерію: {success.Type}")
        };

    private static bool Matches(CalendarEvent calendarEvent, SuccessCriteria success)
    {
        if (!InRange(calendarEvent.Start, success))
            return false;

        if (success.TitleContains is { } title && !calendarEvent.Title.Contains(title, StringComparison.OrdinalIgnoreCase))
            return false;

        return success.Person is not { } person || TextMatching.MentionsName(
            TextMatching.Tokenize(string.Join(' ', calendarEvent.Participants.Prepend(calendarEvent.Title))), person);
    }

    private static bool InRange(DateTime value, SuccessCriteria success)
    {
        var day = DateOnly.FromDateTime(value);
        return (success.From is null || day >= success.From) && (success.To is null || day <= success.To);
    }

    [GeneratedRegex(@"(?<=[.!?…])\s+|\n+")]
    private static partial Regex SentenceBreak();

    [GeneratedRegex(@"\b(уточніть|уточни|вкажіть|вкажи|напишіть|повідомте|підкажіть|підкажи|скажіть|надайте|назвіть)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Request();

    [GeneratedRegex(@"(допомогти|ще щось|щось ще|чимось ще)", RegexOptions.IgnoreCase)]
    private static partial Regex Offer();
}
