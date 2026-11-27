namespace Athena_UI.Logic;

/// <summary>Colours of one theme, from the requirements (section 3).</summary>
public sealed record Palette(
    string Background,
    string Panel,
    string Raised,
    string Text,
    string Muted,
    string Accent,
    string OnAccent,
    string Accent2,
    string Line,
    string Danger)
{
    public static Palette Dark { get; } = new(
        "#0F1512", "#161E1A", "#1C2621", "#E6EDE8", "#9FB0A6",
        "#C6F432", "#141B0A", "#5EE6A8", "#2A3731", "#FF9B8A");

    public static Palette Light { get; } = new(
        "#F3F6F3", "#FFFFFF", "#EAF0EC", "#1E2B25", "#5B6B63",
        "#23774A", "#F5FBF7", "#8DB596", "#D5DFD8", "#A83B2C");

    /// <summary>WCAG contrast ratio of two "#RRGGBB" colours, from 1 to 21.</summary>
    public static double Contrast(string first, string second)
    {
        var (a, b) = (Luminance(first), Luminance(second));
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    /// <summary>The theme text colour that reads best on the given background.</summary>
    public static string ReadableOn(string background) =>
        Contrast(background, Light.Text) >= Contrast(background, Dark.Text) ? Light.Text : Dark.Text;

    private static double Luminance(string hex)
    {
        static double Channel(string part)
        {
            var c = Convert.ToInt32(part, 16) / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(hex.Substring(1, 2))
            + 0.7152 * Channel(hex.Substring(3, 2))
            + 0.0722 * Channel(hex.Substring(5, 2));
    }
}
