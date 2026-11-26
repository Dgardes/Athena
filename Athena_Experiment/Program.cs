using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Athena_Core.Composition;
using Athena_Core.Core;
using Athena_Core.Modules;
using Athena_Core.Modules.Alarm;
using Athena_Core.Storage;
using Athena_Experiment;
using Microsoft.Extensions.DependencyInjection;

const string Usage =
    """
    Параметри:
      --fresh            почати заново (типово виконуються лише відсутні прогони)
      --only S01,S02     лише вказані сценарії
      --interval <сек>   мінімальна пауза між викликами моделі (типово 8)
      --report           лише перебудувати results.csv і summary.md з results_raw.json
      --out <тека>       писати результати в experiment/<тека> (типово в experiment)
      --aggregate a,b,c  звести повтори з тек experiment/a, /b, /c у summary_<n>runs.md
    """;

Console.OutputEncoding = Encoding.UTF8;

var fresh = false;
var reportOnly = false;
var interval = 8.0;
HashSet<string>? only = null;
string? outName = null;
string[]? aggregate = null;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--fresh": fresh = true; break;
        case "--report": reportOnly = true; break;
        case "--only" when i + 1 < args.Length: only = args[++i].Split(',').ToHashSet(StringComparer.OrdinalIgnoreCase); break;
        case "--interval" when i + 1 < args.Length: interval = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
        case "--out" when i + 1 < args.Length: outName = args[++i]; break;
        case "--aggregate" when i + 1 < args.Length: aggregate = args[++i].Split(','); break;
        default:
            Console.WriteLine(Usage);
            return 1;
    }
}

var json = new JsonSerializerOptions
{
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    WriteIndented = true,
    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
};

var root = new DirectoryInfo(AppContext.BaseDirectory);
while (root is not null && !File.Exists(Path.Combine(root.FullName, "Athena.slnx")))
    root = root.Parent;
if (root is null)
{
    Console.WriteLine("Не знайдено Athena.slnx: запустіть стенд із каталогу проєкту.");
    return 1;
}

var folder = Path.Combine(root.FullName, "experiment");
var output = outName is null ? folder : Path.Combine(folder, outName);
var rawPath = Path.Combine(output, "results_raw.json");
var csvPath = Path.Combine(output, "results.csv");
var summaryPath = Path.Combine(output, "summary.md");

var set = JsonSerializer.Deserialize<ScenarioSet>(File.ReadAllText(Path.Combine(folder, "scenarios.json")), json)!;

if (aggregate is not null)
{
    var runs = aggregate
        .Select(name => (Name: name, Results: (IReadOnlyList<RunResult>)JsonSerializer.Deserialize<List<RunResult>>(
            File.ReadAllText(Path.Combine(folder, name, "results_raw.json")), json)!))
        .ToList();
    var target = Path.Combine(folder, $"summary_{runs.Count}runs.md");
    Aggregate.Write(target, set, runs);
    Console.WriteLine($"Записано {target}");
    return 0;
}

Directory.CreateDirectory(output);
var results = !fresh && File.Exists(rawPath)
    ? JsonSerializer.Deserialize<List<RunResult>>(File.ReadAllText(rawPath), json)!
    : [];

// The author may have filled in relevance scores: never overwrite them without a copy.
if (File.Exists(csvPath))
    File.Copy(csvPath, Path.Combine(output,$"results_{DateTime.Now:yyyyMMdd_HHmmss}.bak.csv"), overwrite: true);

if (reportOnly)
{
    Save();
    return 0;
}

var config = AthenaConfig.Load();
await using var llmServices = new ServiceCollection().AddAthenaLlm(config).BuildServiceProvider();
var llm = new ThrottledProvider(llmServices.GetRequiredService<ILLMProvider>(), TimeSpan.FromSeconds(interval));

if (results.Any(r => r.Model != llm.ModelName))
{
    Console.WriteLine($"Попередні прогони виконано іншою моделлю, ніж {llm.ModelName}. Використайте --fresh.");
    return 1;
}

var failuresInRow = 0;
foreach (var scenario in set.Scenarios.Where(s => only is null || only.Contains(s.Id)))
{
    foreach (var configuration in new[] { "A", "B" })
    {
        if (results.Any(r => r.ScenarioId == scenario.Id && r.Configuration == configuration))
            continue;

        Console.Write($"{scenario.Id} {configuration}: ");
        try
        {
            var result = await RunAsync(scenario, configuration);
            results.Add(result);
            Save();
            failuresInRow = 0;
            Console.WriteLine($"запитань {result.ClarifyingQuestions}, дія {(result.ActionDone ? "так" : "ні")}, {result.TimeMs} мс, токенів {result.TotalTokens}");
        }
        catch (LLMException ex)
        {
            Console.WriteLine($"помилка: {ex.Message}");
            if (ex.Message.Contains("API 429"))
            {
                Console.WriteLine($"Вичерпано квоту — зупиняюся. Виконано прогонів: {results.Count} із {set.Scenarios.Count * 2}.");
                return 3;
            }

            if (++failuresInRow >= 3)
            {
                Console.WriteLine("Три помилки поспіль — зупиняюся. Повторний запуск продовжить із пропущених прогонів.");
                return 2;
            }
        }
    }
}

var missing = set.Scenarios.Count * 2 - results.Count;
Console.WriteLine(missing == 0 ? "Усі прогони виконано." : $"Не виконано прогонів: {missing}.");
return missing == 0 || only is not null ? 0 : 2;

async Task<RunResult> RunAsync(Scenario scenario, string configuration)
{
    var services = new ServiceCollection()
        .AddSingleton<TimeProvider>(new ReferenceClock(set.ReferenceDate))
        .AddSingleton<INotificationService, SilentNotifications>()
        .AddSingleton<ILLMProvider>(llm)
        .AddAthena(SqliteStorageProvider.InMemory, withMemory: configuration == "B");

    await using var provider = services.BuildServiceProvider();
    await provider.GetRequiredService<SeedData>().EnsureSeededAsync();

    var calendar = provider.GetRequiredService<ICalendarProvider>();
    var alarm = provider.GetRequiredService<AlarmModule>();
    var clock = provider.GetRequiredService<TimeProvider>();
    var eventsBefore = (await calendar.GetAsync(DateTime.MinValue, DateTime.MaxValue)).Select(e => e.Id).ToHashSet();

    var response = await provider.GetRequiredService<AthenaAgent>()
        .HandleAsync(new UserRequest(scenario.Request, clock.GetLocalNow()));

    var newEvents = (await calendar.GetAsync(DateTime.MinValue, DateTime.MaxValue)).Where(e => !eventsBefore.Contains(e.Id)).ToList();
    var newReminders = (await alarm.GetActiveAsync()).ToList();

    return new RunResult(
        scenario.Id,
        configuration,
        llm.ModelName,
        DateTimeOffset.Now,
        response.Text,
        Metrics.CountClarifyingQuestions(response.Text),
        Metrics.IsActionDone(scenario.Success, response.Text, newEvents, newReminders),
        (long)response.Duration.TotalMilliseconds,
        (long)response.RetryDelay.TotalMilliseconds,
        response.Usage.Input,
        response.Usage.Output,
        response.Usage.Total,
        response.ModelCalls,
        response.ToolInvocations.Select(t => $"{t.ToolName} {t.Arguments} → {(t.Success ? "ok" : t.Result)}").ToList(),
        newEvents.Select(e => $"«{e.Title}» {e.Start:dd.MM HH:mm}–{e.End:HH:mm}").ToList(),
        newReminders.Select(r => $"«{r.Text}» {r.At:dd.MM HH:mm}").ToList());
}

void Save()
{
    File.WriteAllText(rawPath, JsonSerializer.Serialize(results, json));
    Report.WriteCsv(csvPath, set, results);
    Report.WriteSummary(summaryPath, set, results);
}

internal sealed class SilentNotifications : INotificationService
{
    public Task NotifyAsync(string message, CancellationToken ct = default) => Task.CompletedTask;
}
