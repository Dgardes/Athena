using System.Globalization;

namespace Athena_UI.Logic;

/// <summary>Reads a time typed in any of the usual ways: 18:00, 18.00, 18 00, 1800, 18.</summary>
public static class TimeInput
{
    private static readonly char[] Separators = [':', '.', ',', '-', ' '];

    /// <returns>Null only when the text cannot be a time.</returns>
    public static TimeSpan? Parse(string? text)
    {
        var parts = (text ?? "").Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length is 0 or > 2 || parts.Any(p => !p.All(char.IsAsciiDigit)))
            return null;

        string hours, minutes;
        if (parts.Length == 2)
        {
            if (parts[0].Length > 2 || parts[1].Length != 2)
                return null;
            (hours, minutes) = (parts[0], parts[1]);
        }
        else
        {
            // "930" is 9:30 and "1800" is 18:00; one or two digits are whole hours.
            var digits = parts[0];
            if (digits.Length > 4)
                return null;
            (hours, minutes) = digits.Length > 2 ? (digits[..^2], digits[^2..]) : (digits, "0");
        }

        var hour = int.Parse(hours, CultureInfo.InvariantCulture);
        var minute = int.Parse(minutes, CultureInfo.InvariantCulture);
        return hour < 24 && minute < 60 ? new TimeSpan(hour, minute, 0) : null;
    }

    public static string Format(TimeSpan time) => time.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
}
