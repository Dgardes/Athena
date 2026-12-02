using System.Text.RegularExpressions;

namespace Athena_Core.Modules.Calendar;

/// <summary>Reads the hours a person prefers from a preference written in Ukrainian.</summary>
public static partial class PreferenceWindow
{
    /// <returns>Not earlier than / not later than; null when the text does not say.</returns>
    public static (TimeSpan? After, TimeSpan? Before) Parse(string preference)
    {
        var text = preference.ToLowerInvariant();
        if (Range().Match(text) is { Success: true } range)
            return (Time(range.Groups[1], range.Groups[2]), Time(range.Groups[3], range.Groups[4]));

        var after = After().Match(text);
        var before = Before().Match(text);
        return (after.Success ? Time(after.Groups[1], after.Groups[2]) : null,
            before.Success ? Time(before.Groups[1], before.Groups[2]) : null);
    }

    private static TimeSpan? Time(Group hours, Group minutes)
    {
        var h = int.Parse(hours.Value);
        var m = minutes.Success && minutes.Value.Length > 0 ? int.Parse(minutes.Value) : 0;
        return h is >= 0 and <= 24 && m is >= 0 and < 60 ? new TimeSpan(h, m, 0) : null;
    }

    [GeneratedRegex(@"(\d{1,2})[:.](\d{2})\s*[–—-]\s*(\d{1,2})[:.](\d{2})")]
    private static partial Regex Range();

    [GeneratedRegex(@"(?:після|не\s+раніше|з|від)\s+(\d{1,2})(?:[:.](\d{2}))?")]
    private static partial Regex After();

    [GeneratedRegex(@"(?:\bдо|не\s+пізніше)\s+(\d{1,2})(?:[:.](\d{2}))?")]
    private static partial Regex Before();
}
