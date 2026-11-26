using System.Globalization;
using System.Text;

namespace Athena_Experiment;

public static class Report
{
    private static readonly string[] Configurations = ["A", "B"];

    /// <summary>Semicolon-separated with BOM so that Excel with a Ukrainian locale opens it correctly.</summary>
    public static void WriteCsv(string path, ScenarioSet set, IReadOnlyList<RunResult> results)
    {
        var csv = new StringBuilder();
        csv.AppendLine("scenario_id;scenario;configuration;response;clarifying_questions;action_done;time_ms;tokens;relevance_1_5");
        foreach (var scenario in set.Scenarios)
        {
            foreach (var result in results.Where(r => r.ScenarioId == scenario.Id).OrderBy(r => r.Configuration))
            {
                csv.AppendLine(string.Join(';',
                    scenario.Id,
                    Quote(scenario.Request),
                    result.Configuration,
                    Quote(result.Response),
                    result.ClarifyingQuestions,
                    result.ActionDone ? "так" : "ні",
                    result.TimeMs,
                    result.TotalTokens,
                    ""));
            }
        }

        File.WriteAllText(path, csv.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    public static void WriteSummary(string path, ScenarioSet set, IReadOnlyList<RunResult> results)
    {
        var text = new StringBuilder();
        var models = string.Join(", ", results.Select(r => r.Model).Distinct());
        var dates = results.Count == 0 ? "—" : $"{results.Min(r => r.RunAt):dd.MM.yyyy HH:mm} – {results.Max(r => r.RunAt):dd.MM.yyyy HH:mm}";

        text.AppendLine("# Результати експерименту: без пам'яті (A) проти пам'яті (B)").AppendLine();
        text.AppendLine($"- Модель: `{models}`");
        text.AppendLine($"- Час прогонів: {dates}");
        text.AppendLine($"- Умовний поточний час у сценаріях: {set.ReferenceDate:dd.MM.yyyy HH:mm}");
        text.AppendLine($"- Виконано прогонів: {results.Count} із {set.Scenarios.Count * 2}").AppendLine();

        text.AppendLine("## Зведена таблиця").AppendLine();
        text.AppendLine("| Показник | A (без пам'яті) | B (з пам'яттю) |");
        text.AppendLine("|---|---|---|");
        var groups = Configurations.Select(c => results.Where(r => r.Configuration == c).ToList()).ToList();
        Row("Прогонів", g => g.Count.ToString());
        Row("Уточнювальних запитань, усього", g => g.Sum(r => r.ClarifyingQuestions).ToString());
        Row("Дію виконано", g => $"{g.Count(r => r.ActionDone)} з {g.Count}");
        Row("Середній час, с", g => Number(g.Average(r => r.TimeMs) / 1000));
        Row("Медіана часу, с", g => Number(Median(g.Select(r => r.TimeMs)) / 1000));
        Row("Середня кількість токенів", g => Number(g.Average(r => r.TotalTokens), "F0"));
        Row("Середня кількість викликів моделі", g => Number(g.Average(r => r.ModelCalls)));
        Row("Релевантність 1–5 (заповнює автор)", _ => "");

        text.AppendLine().AppendLine("## За сценаріями").AppendLine();
        text.AppendLine("| № | Категорія | Запит | Запитань A / B | Дія A / B | Час A / B, с | Токени A / B |");
        text.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var scenario in set.Scenarios)
        {
            var a = results.FirstOrDefault(r => r.ScenarioId == scenario.Id && r.Configuration == "A");
            var b = results.FirstOrDefault(r => r.ScenarioId == scenario.Id && r.Configuration == "B");
            string Pair(Func<RunResult, string> value) => $"{(a is null ? "—" : value(a))} / {(b is null ? "—" : value(b))}";

            text.AppendLine($"| {scenario.Id} | {scenario.Category} | {scenario.Request} | {Pair(r => r.ClarifyingQuestions.ToString())} " +
                $"| {Pair(r => r.ActionDone ? "так" : "ні")} | {Pair(r => Number(r.TimeMs / 1000.0))} | {Pair(r => r.TotalTokens.ToString())} |");
        }

        text.AppendLine().AppendLine("## Створені події та нагадування").AppendLine();
        foreach (var result in results.OrderBy(r => r.ScenarioId).ThenBy(r => r.Configuration))
        {
            var created = result.CreatedEvents.Select(e => "подія " + e)
                .Concat(result.CreatedReminders.Select(r => "нагадування " + r))
                .ToList();
            if (created.Count > 0)
                text.AppendLine($"- {result.ScenarioId} {result.Configuration}: {string.Join("; ", created)}");
        }

        text.AppendLine().AppendLine(Method);
        File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));

        void Row(string name, Func<List<RunResult>, string> value) =>
            text.AppendLine($"| {name} | {string.Join(" | ", groups.Select(g => g.Count == 0 ? "—" : value(g)))} |");
    }

    private const string Method =
        """
        ## Як проводився експеримент

        - **A:** `NullMemoryService`, модуль People не підключено. Доступні лише Calendar та Alarm.
        - **B:** пам'ять People Graph додається до системного промпту, інструменти People доступні.
        - Модель, системна інструкція та seed-дані однакові. Перед кожним прогоном створюється нова база в пам'яті, історії розмови немає.
        - Кожен прогін — один запит користувача; на уточнювальні запитання стенд не відповідає.

        ## Як рахувалися метрики

        - **Уточнювальні запитання:** речення фінальної відповіді, що закінчуються на «?», а також речення з проханням надати дані («уточніть», «вкажіть», «напишіть», «повідомте», «підкажіть», «скажіть», «надайте», «назвіть»). Ввічливі пропозиції подальшої допомоги не враховуються. Це евристика: перелік пунктів без «?» рахується як одне прохання.
        - **Дію виконано:** перевірка стану після прогону за критерієм зі `scenarios.json` (створено подію чи нагадування в потрібному періоді з потрібною людиною; для запитань — у відповіді є очікуваний факт). Дотримання вподобань (час доби, тривалість) критерій не перевіряє — див. список створених подій.
        - **Час:** від запиту до фінальної відповіді, без пауз стенда та очікування перед повторними спробами.
        - **Токени:** сума `totalTokenCount` усіх викликів моделі (разом із внутрішніми міркуваннями моделі).

        ## Обмеження

        - Один прогін на клітинку; відповіді моделі недетерміновані.
        - Сценарії та критерії склав ШІ-2, знаючи вміст тестової пам'яті; їх має перевірити автор.
        - Системна інструкція в обох конфігураціях прямо вимагає запитувати, якщо бракує суттєвих даних; це впливає на кількість запитань.
        """;

    private static double Median(IEnumerable<long> values)
    {
        var sorted = values.Order().ToList();
        var middle = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2.0;
    }

    private static string Number(double value, string format = "F1") => value.ToString(format, CultureInfo.InvariantCulture);

    private static string Quote(string value) => $"\"{value.Replace("\"", "\"\"")}\"";
}
