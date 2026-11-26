using System.Globalization;
using System.Text;

namespace Athena_Experiment;

/// <summary>Mean and spread of the metrics over repeated runs of the whole experiment.</summary>
public static class Aggregate
{
    private static readonly string[] Configurations = ["A", "B"];

    public sealed record Spread(double Mean, double Deviation, double Min, double Max);

    /// <summary>Sample standard deviation (n − 1); zero for a single value.</summary>
    public static Spread Describe(IReadOnlyList<double> values)
    {
        var mean = values.Average();
        var deviation = values.Count < 2 ? 0 : Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / (values.Count - 1));
        return new Spread(mean, deviation, values.Min(), values.Max());
    }

    public static void Write(string path, ScenarioSet set, IReadOnlyList<(string Name, IReadOnlyList<RunResult> Results)> runs)
    {
        var text = new StringBuilder();
        var all = runs.SelectMany(r => r.Results).ToList();
        var count = runs.Count;

        text.AppendLine($"# Зведення повторів експерименту ({count})").AppendLine();
        text.AppendLine($"- Модель: `{string.Join(", ", all.Select(r => r.Model).Distinct())}`");
        text.AppendLine($"- Умовний поточний час у сценаріях: {set.ReferenceDate:dd.MM.yyyy HH:mm}");
        for (var i = 0; i < count; i++)
        {
            var (name, results) = runs[i];
            text.AppendLine($"- Повтор {i + 1} (`{name}`): {results.Count} із {set.Scenarios.Count * 2} прогонів, {results.Min(r => r.RunAt):dd.MM HH:mm}–{results.Max(r => r.RunAt):HH:mm}");
        }

        text.AppendLine().AppendLine("## Показники за конфігураціями").AppendLine();
        text.AppendLine("Значення повтору обчислено по всіх сценаріях конфігурації; далі — середнє між повторами, стандартне відхилення (n − 1) та мінімум–максимум.").AppendLine();
        text.AppendLine($"| Показник | Конфігурація | {string.Join(" | ", Enumerable.Range(1, count).Select(i => $"Повтор {i}"))} | Середнє | Ст. відхилення | Мін–макс |");
        text.AppendLine($"|---|---|{string.Concat(Enumerable.Repeat("---|", count))}---|---|---|");

        Metric("Дію виконано, сценаріїв", g => g.Count(r => r.ActionDone), "0.##");
        Metric("Уточнювальних запитань, усього", g => g.Sum(r => r.ClarifyingQuestions), "0.##");
        Metric("Середній час, с", g => g.Average(r => r.TimeMs) / 1000, "0.00");
        Metric("Медіана часу, с", g => Median(g.Select(r => r.TimeMs / 1000.0)), "0.00");
        Metric("Середня кількість токенів", g => g.Average(r => r.TotalTokens), "0");
        Metric("Середня кількість викликів моделі", g => g.Average(r => r.ModelCalls), "0.00");

        text.AppendLine().AppendLine("## За сценаріями").AppendLine();
        text.AppendLine("«Дія» — у скількох повторах виконано; «Запитань» — сума за всі повтори; час — середнє (мін–макс).").AppendLine();
        text.AppendLine("| № | Конфігурація | Дія | Запитань | Час, с | Токени, середнє |");
        text.AppendLine("|---|---|---|---|---|---|");
        foreach (var scenario in set.Scenarios)
        {
            foreach (var configuration in Configurations)
            {
                var cell = all.Where(r => r.ScenarioId == scenario.Id && r.Configuration == configuration).ToList();
                if (cell.Count == 0)
                    continue;

                var time = Describe(cell.Select(r => r.TimeMs / 1000.0).ToList());
                text.AppendLine($"| {scenario.Id} | {configuration} | {cell.Count(r => r.ActionDone)} з {cell.Count} | {cell.Sum(r => r.ClarifyingQuestions)} " +
                    $"| {Number(time.Mean, "0.0")} ({Number(time.Min, "0.0")}–{Number(time.Max, "0.0")}) | {Number(cell.Average(r => r.TotalTokens), "0")} |");
            }
        }

        text.AppendLine().AppendLine("## Створені події та нагадування за повторами").AppendLine();
        foreach (var scenario in set.Scenarios)
        {
            foreach (var configuration in Configurations)
            {
                var created = runs.Select(run => run.Results
                    .Where(r => r.ScenarioId == scenario.Id && r.Configuration == configuration)
                    .SelectMany(r => r.CreatedEvents.Select(e => "подія " + e).Concat(r.CreatedReminders.Select(x => "нагадування " + x)))
                    .ToList()).ToList();

                if (created.All(items => items.Count == 0))
                    continue;

                text.AppendLine($"- {scenario.Id} {configuration}:");
                for (var i = 0; i < count; i++)
                    text.AppendLine($"  - повтор {i + 1}: {(created[i].Count == 0 ? "нічого" : string.Join("; ", created[i]))}");
            }
        }

        text.AppendLine().AppendLine("Метод проведення та підрахунку описано в `summary.md` кожного повтору. Така мала кількість повторів показує лише орієнтовну мінливість.");
        File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));

        void Metric(string name, Func<List<RunResult>, double> value, string format)
        {
            foreach (var configuration in Configurations)
            {
                var values = runs.Select(run => value(run.Results.Where(r => r.Configuration == configuration).ToList())).ToList();
                var spread = Describe(values);
                text.AppendLine($"| {name} | {configuration} | {string.Join(" | ", values.Select(v => Number(v, format)))} " +
                    $"| {Number(spread.Mean, "0.##")} | {Number(spread.Deviation, "0.##")} | {Number(spread.Min, format)}–{Number(spread.Max, format)} |");
            }
        }
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToList();
        var middle = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }

    private static string Number(double value, string format) => value.ToString(format, CultureInfo.InvariantCulture);
}
