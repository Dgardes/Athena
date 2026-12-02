using System.Globalization;
using System.Text;
using Athena_Core.Composition;
using Athena_Core.Core;
using Athena_Core.Modules;
using Athena_Core.Storage;
using Microsoft.Extensions.DependencyInjection;

const string Usage =
    """
    Параметри:
      --no-memory           конфігурація без пам'яті
      --fresh               тимчасова база з тестовими даними (у пам'яті)
      --db <шлях>           файл бази (типово %LOCALAPPDATA%\Athena\athena.db)
      --now <дата-час>      умовний поточний час, наприклад 2026-11-26T09:00
      --ask <текст>         виконати запит і вийти (можна вказати кілька разів)
      --demo-seed [дата]    створити заново базу з демо-даними відносно дати yyyy-MM-dd (типово сьогодні) і вийти;
                            основну базу перезаписує лише з --force
    Команди в чаті: /reset — нова розмова, /undo — скасувати останні зміни асистента,
    /settings — самостійність асистента, /set <дія> ask|auto|off — змінити її, /exit — вихід.
    """;

Console.OutputEncoding = Encoding.UTF8;
// UTF-16 input is what the Windows console needs to deliver Cyrillic text intact.
if (!Console.IsInputRedirected && OperatingSystem.IsWindows())
    Console.InputEncoding = Encoding.Unicode;

var withMemory = true;
var databasePath = AthenaSetup.DefaultDatabasePath;
DateTime? now = null;
var questions = new List<string>();
DateOnly? demoDay = null;
var force = false;

for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--no-memory": withMemory = false; break;
        case "--fresh": databasePath = SqliteStorageProvider.InMemory; break;
        case "--db" when i + 1 < args.Length: databasePath = args[++i]; break;
        case "--now" when i + 1 < args.Length: now = DateTime.Parse(args[++i], CultureInfo.InvariantCulture); break;
        case "--ask" when i + 1 < args.Length: questions.Add(args[++i]); break;
        case "--force": force = true; break;
        case "--demo-seed":
            demoDay = DateOnly.FromDateTime(DateTime.Today);
            if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                if (!DateOnly.TryParseExact(args[++i], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                {
                    Console.WriteLine($"Некоректна дата: {args[i]}. Формат: yyyy-MM-dd.");
                    return 1;
                }
                demoDay = day;
            }
            break;
        default:
            Console.WriteLine(Usage);
            return args[i] is "--help" or "-h" ? 0 : 1;
    }
}

if (demoDay is { } dayX)
    return await DemoSeedAsync(dayX);

try
{
    var config = AthenaConfig.Load();
    var services = new ServiceCollection();
    if (now is { } start)
        services.AddSingleton<TimeProvider>(new ReferenceClock(start));
    services.AddSingleton<INotificationService, ConsoleNotificationService>();
    services.AddAthenaLlm(config);
    services.AddAthena(databasePath, withMemory);

    await using var provider = services.BuildServiceProvider();
    await provider.GetRequiredService<SeedData>().EnsureSeededAsync();
    // The same setting as in the app, which shares the database.
    await provider.GetRequiredService<MemorySwitch>().LoadAsync();

    var agent = provider.GetRequiredService<AthenaAgent>();
    var session = provider.GetRequiredService<SessionManager>();
    var reminders = provider.GetRequiredService<IReminderMonitor>();
    var clock = provider.GetRequiredService<TimeProvider>();
    var llm = provider.GetRequiredService<ILLMProvider>();

    Console.WriteLine($"Athena · {llm.ModelName} · пам'ять {(withMemory ? "увімкнена" : "вимкнена")} · {clock.GetLocalNow():yyyy-MM-dd HH:mm}");

    if (questions.Count > 0)
    {
        foreach (var question in questions)
        {
            Console.WriteLine($"\nВи> {question}");
            if (!await AskAsync(question))
                return 2;
        }

        return 0;
    }

    Console.WriteLine("Напишіть запит (/exit — вихід).");
    using var stop = new CancellationTokenSource();
    var watcher = WatchRemindersAsync(stop.Token);

    while (true)
    {
        Console.Write("\nВи> ");
        var line = Console.ReadLine()?.Trim();
        if (line is null or "/exit")
            break;
        if (line.Length == 0)
            continue;
        if (line == "/reset")
        {
            session.Reset();
            Console.WriteLine("Почато нову розмову.");
            continue;
        }

        await AskAsync(line);
    }

    stop.Cancel();
    await watcher;
    return 0;

    async Task<bool> AskAsync(string text)
    {
        if (text == "/undo")
        {
            Console.WriteLine((await agent.UndoLastAsync()).Message);
            return true;
        }

        if (await provider.GetRequiredService<SettingsCommands>().TryHandleAsync(text) is { } reply)
        {
            Console.WriteLine(reply);
            return true;
        }

        try
        {
            var response = await agent.HandleAsync(new UserRequest(text, clock.GetLocalNow()));
            foreach (var call in response.ToolInvocations)
                Console.WriteLine($"  [{(call.Success ? "ok" : "помилка")}] {call.ToolName} {call.Arguments}");
            Console.WriteLine($"Athena> {response.Text}");
            if (response.ProposalId is not null)
                Console.WriteLine("  (напишіть «так» або «ні»)");
            if (response.ChangeId is not null)
                Console.WriteLine("  (скасувати: /undo)");
            Console.WriteLine($"  ({response.Duration.TotalSeconds:F1} с, токенів: {response.Usage.Total}, викликів моделі: {response.ModelCalls})");
            return true;
        }
        catch (LLMException ex)
        {
            Console.WriteLine($"Помилка: {ex.Message}");
            if (ex.ChangeId is not null)
                Console.WriteLine($"До збою вже виконано: {string.Join("; ", ex.Performed)} (скасувати: /undo)");
            return false;
        }
    }

    async Task WatchRemindersAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
        try
        {
            do
            {
                await reminders.DeliverDueAsync(ct);
            }
            while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException)
        {
            // Normal exit.
        }
    }
}
catch (Exception ex) when (ex is InvalidOperationException or IOException)
{
    Console.WriteLine($"Помилка запуску: {ex.Message}");
    return 1;
}

// Recreates the database with the demo data; no model or key is needed.
async Task<int> DemoSeedAsync(DateOnly dayX)
{
    if (databasePath == SqliteStorageProvider.InMemory)
    {
        Console.WriteLine("Для --demo-seed потрібен файл бази: --db <шлях> або ATHENA_DB.");
        return 1;
    }

    var fullPath = Path.GetFullPath(databasePath);
    if (!force && string.Equals(fullPath, Path.GetFullPath(AthenaSetup.MainDatabasePath), StringComparison.OrdinalIgnoreCase))
    {
        Console.WriteLine($"Увага: {fullPath} — основна база, демо-дані її перезаписали б. " +
            "Вкажіть інший файл (--db або ATHENA_DB) або додайте --force.");
        return 1;
    }

    try
    {
        foreach (var file in new[] { fullPath, fullPath + "-wal", fullPath + "-shm", fullPath + "-journal" })
            File.Delete(file);

        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(new ReferenceClock(now ?? dayX.ToDateTime(TimeOnly.FromDateTime(DateTime.Now))));
        services.AddAthena(fullPath, withMemory: true);
        await using (var provider = services.BuildServiceProvider())
            await provider.GetRequiredService<DemoSeedData>().SeedAsync(dayX);

        var first = DemoSeedData.FirstDay(dayX);
        Console.WriteLine($"Демо-базу створено: {fullPath}");
        Console.WriteLine($"День Х: {dayX:yyyy-MM-dd} ({dayX.DayOfWeek}), розклад {first:dd.MM}–{first.AddDays(13):dd.MM}.");
        Console.WriteLine($"Сценарій: dotnet run --project Athena_Console -- --db \"{fullPath}\" --now {dayX:yyyy-MM-dd}T15:00");
        Console.WriteLine($"Застосунок: $env:ATHENA_DB = \"{fullPath}\"");
        return 0;
    }
    catch (IOException ex)
    {
        Console.WriteLine($"Не вдалося створити базу: {ex.Message}");
        return 1;
    }
}

internal sealed class ConsoleNotificationService : INotificationService
{
    public Task NotifyAsync(string message, CancellationToken ct = default)
    {
        Console.WriteLine($"\n*** {message} ***");
        return Task.CompletedTask;
    }
}
