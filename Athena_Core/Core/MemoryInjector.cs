using System.Globalization;
using System.Text;

namespace Athena_Core.Core;

/// <summary>Builds the system prompt: fixed instructions, current time and the memory snapshot.</summary>
public sealed class MemoryInjector(IMemoryService memory, TimeProvider clock)
{
    private const string Instructions =
        """
        Ти — Athena, персональний асистент користувача. Відповідай українською, стисло.
        Виконуй дії за допомогою інструментів.
        Якщо все потрібне відомо із запиту, контексту або інструментів — дій одразу, не проси підтвердження.
        Якщо суттєвих даних бракує (хто це, коли зручно, скільки триває) і дізнатися їх неможливо — не вигадуй: постав уточнювальні запитання і не виконуй дію.
        Не вигадуй відомостей про людей.
        Не стверджуй, що дію виконано, якщо інструмент не повернув успіх.
        Якщо інструмент повернув помилку, прямо скажи, що не вдалося, і не роби висновків про дані: помилка не означає, що даних немає.
        Не додавай наприкінці пропозицій допомогти ще чимось.
        """;

    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("uk-UA");

    public async Task<string> BuildSystemPromptAsync(string query, CancellationToken ct = default)
    {
        var snapshot = await memory.GetRelevantContextAsync(query, ct);
        var prompt = new StringBuilder(Instructions).AppendLine().AppendLine();

        AppendCurrentTime(prompt, clock.GetLocalNow().DateTime);
        if (snapshot.IsEmpty)
            return prompt.ToString();

        prompt.AppendLine().AppendLine("Пам'ять про користувача (вважай ці дані достовірними):");
        AppendSection(prompt, "Люди", snapshot.People);
        AppendSection(prompt, "Попередні епізоди", snapshot.Episodes);
        AppendSection(prompt, "Найближчі події в календарі", snapshot.UpcomingEvents);
        return prompt.ToString();
    }

    private static void AppendCurrentTime(StringBuilder prompt, DateTime now)
    {
        var monday = now.Date.AddDays(-(((int)now.DayOfWeek + 6) % 7));
        prompt.AppendLine($"Зараз: {now.ToString("yyyy-MM-dd HH:mm, dddd", Culture)}.");
        prompt.AppendLine($"Поточний тиждень: з {monday:yyyy-MM-dd} (понеділок) по {monday.AddDays(6):yyyy-MM-dd} (неділя).");
        prompt.AppendLine($"Наступний тиждень: з {monday.AddDays(7):yyyy-MM-dd} по {monday.AddDays(13):yyyy-MM-dd}.");
    }

    private static void AppendSection(StringBuilder prompt, string title, IReadOnlyList<string> lines)
    {
        if (lines.Count == 0)
            return;

        prompt.AppendLine($"{title}:");
        foreach (var line in lines)
            prompt.AppendLine($"- {line}");
    }
}
