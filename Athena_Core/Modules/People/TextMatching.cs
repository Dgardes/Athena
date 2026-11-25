using System.Text.RegularExpressions;

namespace Athena_Core.Modules.People;

/// <summary>
/// Keyword search without embeddings. Ukrainian inflection is handled by comparing
/// stems: "Олена" matches "Оленою", "Вадим" matches "Вадимом".
/// </summary>
public static partial class TextMatching
{
    private const string TrailingVowels = "аеєиіїоуюяьй";

    // Words that occur in almost any request and would match unrelated records.
    private static readonly string[] StopStems =
    [
        "зустр", "признач", "нагад", "тижн", "тижд", "годин", "хвилин", "сьогодн", "завтра",
        "постав", "створ", "запит", "будь", "ласка", "мені", "мене", "який", "яка", "коли", "скільк"
    ];

    public static IReadOnlyList<string> Tokenize(string text) =>
        WordPattern().Matches(text.ToLowerInvariant().Replace('’', '\'').Replace('ʼ', '\''))
            .Select(m => m.Value)
            .ToList();

    /// <summary>True when one of the tokens is an inflected form of the name.</summary>
    public static bool MentionsName(IReadOnlyList<string> tokens, string name) =>
        Tokenize(name).Any(part =>
        {
            var stem = Stem(part);
            // The length limit keeps "Марія" from matching "маршрут"-like long words.
            return stem.Length >= 3 && tokens.Any(t => t.StartsWith(stem, StringComparison.Ordinal) && t.Length <= stem.Length + 4);
        });

    /// <summary>Meaningful words of a query, cut to a common prefix.</summary>
    public static IReadOnlyList<string> Keywords(string text) =>
        Tokenize(text)
            .Where(t => t.Length >= 4 && !StopStems.Any(s => t.StartsWith(s, StringComparison.Ordinal)))
            .Select(t => t.Length > 5 ? t[..5] : t)
            .Distinct()
            .ToList();

    public static bool ContainsAnyKeyword(string text, IReadOnlyList<string> keywords)
    {
        var words = Tokenize(text);
        return keywords.Any(k => words.Any(w => w.StartsWith(k, StringComparison.Ordinal)));
    }

    private static string Stem(string word) =>
        word.Length > 3 && TrailingVowels.Contains(word[^1]) ? word[..^1] : word;

    [GeneratedRegex(@"[\p{L}\p{Nd}']+")]
    private static partial Regex WordPattern();
}
