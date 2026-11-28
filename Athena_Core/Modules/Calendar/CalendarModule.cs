using System.Globalization;
using System.Text.Json.Nodes;
using Athena_Core.Core;
using static Athena_Core.Modules.ToolSupport;

namespace Athena_Core.Modules.Calendar;

/// <summary>Events and free-time search. Uses People and Alarm only through the module context.</summary>
public sealed class CalendarModule(ICalendarProvider calendar, TimeProvider clock, ICategoryStore categories)
    : IChangingModule, IPromptSection
{
    private const int DefaultReminderMinutes = 60;
    private const int MaxRangeDays = 62;

    public string Id => ModuleIds.Calendar;

    public string Name => "Calendar";

    public IReadOnlyList<ToolDefinition> GetTools() =>
    [
        Tool("create_event",
            "Створити подію в календарі. Нагадування про подію ставиться автоматично.",
            ("title", Text("Назва події"), true),
            ("start", Text("Початок, yyyy-MM-ddTHH:mm"), true),
            ("duration_minutes", Integer("Тривалість у хвилинах"), true),
            ("participants", TextList("Імена учасників, крім користувача"), false),
            ("reminder_minutes_before", Integer("За скільки хвилин нагадати (типово 60, 0 — без нагадування)"), false),
            ("category", Text("Категорія події: назва зі списку категорій у системному повідомленні"), false),
            ("priority", Text("Пріоритет: low, normal (типово) або high"), false))
            with { Label = "створення події" },
        Tool("update_task",
            "Позначити подію виконаною (чи зняти позначку) або змінити її пріоритет. Ідентифікатор береться з get_events.",
            ("event_id", Text("Ідентифікатор події"), true),
            ("done", Flag("true — виконано, false — зняти позначку"), false),
            ("priority", Text("low, normal або high"), false))
            with { Label = "позначка задачі" },
        Tool("get_events",
            "Отримати події за період (включно).",
            ("date_from", Text("Перша дата, yyyy-MM-dd"), true),
            ("date_to", Text("Остання дата, yyyy-MM-dd; типово та сама, що date_from"), false))
            with { Label = "читання календаря" },
        Tool("move_event",
            "Перенести чи подовжити наявну подію або змінити її категорію. Ідентифікатор береться з get_events. " +
            "Для перенесення завжди використовуй цей інструмент, а не видалення й створення заново. " +
            "Коли зсуваєш кілька подій уперед, починай з найпізнішої.",
            ("event_id", Text("Ідентифікатор події"), true),
            ("start", Text("Новий початок, yyyy-MM-ddTHH:mm; без нього початок не змінюється"), false),
            ("end", Text("Новий кінець, yyyy-MM-ddTHH:mm; без нього тривалість не змінюється"), false),
            ("category", Text("Нова категорія: назва зі списку категорій; без неї категорія не змінюється"), false))
            with { Label = "перенесення події" },
        Tool("delete_event",
            "Видалити подію разом з її нагадуваннями (не для перенесення). Ідентифікатор береться з get_events.",
            ("event_id", Text("Ідентифікатор події"), true))
            with { Label = "видалення події" },
        Tool("find_free_slot",
            "Знайти вільні вікна в календарі: найраніше вікно кожного дня періоду.",
            ("duration_minutes", Integer("Потрібна тривалість у хвилинах"), true),
            ("date_from", Text("Перша дата, yyyy-MM-dd"), true),
            ("date_to", Text("Остання дата, yyyy-MM-dd"), true),
            ("time_of_day", Text("morning (8–12), afternoon (12–17), evening (17–22) або any (9–21)"), false),
            ("not_before", Text("Не пропонувати час раніше цього, HH:mm (наприклад, з уподобань людини «після 18:00»)"), false))
            with { Label = "пошук вільного часу" }
    ];

    public async Task<string?> BuildAsync(string query, CancellationToken ct = default)
    {
        var names = (await categories.GetAllAsync(ct)).Select(c => c.Name).ToList();
        return names.Count == 0
            ? null
            : $"Категорії подій: {string.Join(", ", names)}. Створюючи подію, вкажи в category відповідну; " +
              "якщо жодна не підходить, не вказуй.";
    }

    public Task<ModuleResult> ExecuteAsync(string toolName, JsonObject parameters, IModuleContext ctx, CancellationToken ct = default) =>
        toolName switch
        {
            "create_event" => CreateEventAsync(parameters, ctx, ct),
            "get_events" => GetEventsAsync(parameters, ct),
            "move_event" => MoveEventAsync(parameters, ctx, ct),
            "delete_event" => DeleteEventAsync(parameters, ctx, ct),
            "update_task" => UpdateTaskAsync(parameters, ct),
            "find_free_slot" => FindFreeSlotAsync(parameters, ct),
            _ => Task.FromResult(ModuleResult.Fail($"Невідомий інструмент: {toolName}"))
        };

    public ActionKind? GetActionKind(string toolName) => toolName switch
    {
        "create_event" => ActionKind.CreateEvent,
        "move_event" or "update_task" => ActionKind.MoveEvent,
        "delete_event" => ActionKind.DeleteEvent,
        _ => null
    };

    public async Task<ModuleResult> DescribeAsync(
        string toolName, JsonObject parameters, IReadOnlyList<PendingAction> earlier, CancellationToken ct = default)
    {
        if (toolName == "create_event")
        {
            var title = parameters.RequiredString("title");
            var start = parameters.RequiredDateTime("start");
            var end = start.AddMinutes(parameters.OptionalInt("duration_minutes") ?? 0);
            if (end <= start)
                return ModuleResult.Fail("Тривалість має бути додатною.");
            if (start < clock.GetLocalNow().DateTime)
                return ModuleResult.Fail($"Час {Format(start)} уже минув.");

            // With other changes waiting, a conflict may disappear before this one runs.
            var conflicts = earlier.Count == 0 ? await calendar.GetAsync(start, end, ct) : [];
            if (conflicts.Count > 0)
                return Busy(conflicts);

            var participants = parameters.StringList("participants");
            var with = participants.Count > 0 ? $", учасники: {string.Join(", ", participants)}" : "";
            var (category, unknown) = await FindCategoryAsync(parameters, ct);
            if (unknown is not null)
                return ModuleResult.Fail(unknown);
            var of = category is null ? "" : $", категорія: {category.Name}";
            return ModuleResult.Ok($"нова подія «{title}»: {Show(start, end)}{with}{of}");
        }

        var id = parameters.RequiredString("event_id");
        var original = await FindEventAsync(id, ct);
        if (original is null)
            return ModuleResult.Fail($"Подію {id} не знайдено.");
        if (toolName == "delete_event")
            return ModuleResult.Ok($"видалити подію «{original.Title}» ({Show(original.Start, original.End)})");
        if (toolName == "update_task")
            return DescribeTask(original, parameters);

        var (moved, _, error) = await PlanMoveAsync(parameters, ct);
        if (error is not null && earlier.Count == 0)
            return ModuleResult.Fail(error);

        if (moved is not null && moved.Start == original.Start && moved.End == original.End)
        {
            var (category, _) = await FindCategoryAsync(parameters, ct);
            return ModuleResult.Ok($"змінити категорію «{original.Title}» на «{category!.Name}»");
        }

        var target = moved is null ? "на новий час" : $"→ {Show(moved.Start, moved.End)}";
        return ModuleResult.Ok($"перенести «{original.Title}»: {Show(original.Start, original.End)} {target}");
    }

    private static string Show(DateTime start, DateTime end) =>
        $"{start.ToString("dd.MM HH:mm", CultureInfo.InvariantCulture)}–{end.ToString("HH:mm", CultureInfo.InvariantCulture)}";

    private async Task<ModuleResult> CreateEventAsync(JsonObject args, IModuleContext ctx, CancellationToken ct)
    {
        var title = args.RequiredString("title");
        var start = args.RequiredDateTime("start");
        var minutes = args.OptionalInt("duration_minutes") ?? 0;
        if (minutes is <= 0 or > 24 * 60)
            return ModuleResult.Fail("Тривалість має бути від 1 до 1440 хвилин.");

        var now = clock.GetLocalNow().DateTime;
        if (start < now)
            return ModuleResult.Fail($"Час {Format(start)} уже минув.");

        var end = start.AddMinutes(minutes);
        var conflicts = await calendar.GetAsync(start, end, ct);
        if (conflicts.Count > 0)
            return Busy(conflicts);

        var (category, unknown) = await FindCategoryAsync(args, ct);
        if (unknown is not null)
            return ModuleResult.Fail(unknown);

        var participants = new List<string>();
        foreach (var name in args.StringList("participants"))
            participants.Add(await ResolveNameAsync(name, ctx, ct));

        var calendarEvent = new CalendarEvent(NewId(), title, start, end, participants)
        {
            CategoryId = category?.Id,
            Priority = ParsePriority(args) ?? TaskPriority.Normal,
            StatusChangedAt = clock.GetLocalNow()
        };
        await calendar.AddAsync(calendarEvent, ct);

        var reminder = await AddReminderAsync(calendarEvent, args.OptionalInt("reminder_minutes_before") ?? DefaultReminderMinutes, ctx, ct);
        return Result(new { created = calendarEvent, reminder });
    }

    /// <summary>Full name from the People Graph when it is available and unambiguous.</summary>
    private static async Task<string> ResolveNameAsync(string name, IModuleContext ctx, CancellationToken ct)
    {
        var found = await ctx.CallModuleAsync(ModuleIds.People, "find_person", new JsonObject { ["query"] = name }, ct);
        if (!found.Success)
            return name;

        // Only the result format is shared with the People module, not its types.
        return JsonNode.Parse(found.Content) is JsonArray { Count: 1 } people
            ? people[0]?["Name"]?.GetValue<string>() ?? name
            : name;
    }

    private async Task<string> AddReminderAsync(CalendarEvent calendarEvent, int minutesBefore, IModuleContext ctx, CancellationToken ct)
    {
        if (minutesBefore <= 0)
            return "без нагадування";

        var at = calendarEvent.Start.AddMinutes(-minutesBefore);
        if (at <= clock.GetLocalNow().DateTime)
            return "нагадування не поставлено: час нагадування вже минув";

        var result = await ctx.CallModuleAsync(ModuleIds.Alarm, "set_reminder", new JsonObject
        {
            ["text"] = $"{calendarEvent.Title} о {calendarEvent.Start:HH:mm}",
            ["at"] = Format(at),
            ["event_id"] = calendarEvent.Id
        }, ct);

        return result.Success ? $"нагадування на {Format(at)}" : $"нагадування не поставлено: {result.Content}";
    }

    private async Task<ModuleResult> GetEventsAsync(JsonObject args, CancellationToken ct)
    {
        var from = args.RequiredDateTime("date_from").Date;
        var to = args.OptionalString("date_to") is null ? from : args.RequiredDateTime("date_to").Date;
        var events = await calendar.GetAsync(from, to.AddDays(1), ct);
        var names = (await categories.GetAllAsync(ct)).ToDictionary(c => c.Id, c => c.Name);
        return Result(events.Select(e => new
        {
            e.Id,
            e.Title,
            e.Start,
            e.End,
            e.Participants,
            Category = e.CategoryId is null ? null : names.GetValueOrDefault(e.CategoryId),
            e.Description,
            Priority = e.Priority == TaskPriority.Normal ? null : e.Priority.ToString().ToLowerInvariant(),
            e.Done
        }));
    }

    private static TaskPriority? ParsePriority(JsonObject args)
    {
        if (args.OptionalString("priority") is not { } text)
            return null;

        return text.ToLowerInvariant() switch
        {
            "low" => TaskPriority.Low,
            "normal" => TaskPriority.Normal,
            "high" => TaskPriority.High,
            _ => throw new ArgumentException($"Невідомий пріоритет: {text}. Можливі: low, normal, high.")
        };
    }

    private static ModuleResult DescribeTask(CalendarEvent original, JsonObject parameters)
    {
        var parts = new List<string>();
        if (parameters.OptionalBool("done") is { } done)
            parts.Add(done ? "позначити виконаною" : "зняти позначку «Готово»");
        if (ParsePriority(parameters) is { } priority)
        {
            var name = priority switch { TaskPriority.High => "високий", TaskPriority.Low => "низький", _ => "звичайний" };
            parts.Add($"пріоритет — {name}");
        }

        return parts.Count == 0
            ? ModuleResult.Fail("Не вказано, що змінити: done або priority.")
            : ModuleResult.Ok($"«{original.Title}» ({Show(original.Start, original.End)}): {string.Join(", ", parts)}");
    }

    private async Task<ModuleResult> UpdateTaskAsync(JsonObject args, CancellationToken ct)
    {
        var id = args.RequiredString("event_id");
        if (await FindEventAsync(id, ct) is not { } original)
            return ModuleResult.Fail($"Подію {id} не знайдено.");

        var done = args.OptionalBool("done");
        var priority = ParsePriority(args);
        if (done is null && priority is null)
            return ModuleResult.Fail("Не вказано, що змінити: done або priority.");

        var updated = original with
        {
            Done = done ?? original.Done,
            Priority = priority ?? original.Priority,
            StatusChangedAt = done is null || done == original.Done ? original.StatusChangedAt : clock.GetLocalNow()
        };
        await calendar.UpdateAsync(updated, ct);
        return Result(new { updated });
    }

    /// <summary>The category named in the arguments, or the reason it cannot be used.</summary>
    private async Task<(EventCategory? Category, string? Error)> FindCategoryAsync(JsonObject args, CancellationToken ct)
    {
        if (args.OptionalString("category") is not { } name)
            return (null, null);

        var all = await categories.GetAllAsync(ct);
        var found = all.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        return found is not null
            ? (found, null)
            : (null, $"Немає категорії «{name}». Доступні: {string.Join(", ", all.Select(c => c.Name))}.");
    }

    /// <summary>All checks run before anything changes, so a refused move leaves the event as it was.</summary>
    private async Task<ModuleResult> MoveEventAsync(JsonObject args, IModuleContext ctx, CancellationToken ct)
    {
        var (moved, original, error) = await PlanMoveAsync(args, ct);
        if (error is not null)
            return ModuleResult.Fail(error);

        await calendar.UpdateAsync(moved!, ct);
        await MoveRemindersAsync(moved!, moved!.Start - original!.Start, ctx, ct);
        return Result(new { moved });
    }

    private async Task<(CalendarEvent? Moved, CalendarEvent? Original, string? Error)> PlanMoveAsync(
        JsonObject args, CancellationToken ct)
    {
        var id = args.RequiredString("event_id");
        var original = await FindEventAsync(id, ct);
        if (original is null)
            return (null, null, $"Подію {id} не знайдено.");

        var start = args.OptionalString("start") is null ? original.Start : args.RequiredDateTime("start");
        var end = args.OptionalString("end") is null ? start + (original.End - original.Start) : args.RequiredDateTime("end");
        var now = clock.GetLocalNow().DateTime;
        var (category, unknown) = await FindCategoryAsync(args, ct);
        if (unknown is not null)
            return (null, null, unknown);

        var categoryId = category?.Id ?? original.CategoryId;
        if (start == original.Start && end == original.End)
        {
            // Only the category changes, so the time rules do not apply.
            return categoryId == original.CategoryId
                ? (null, null, "Новий час не відрізняється від поточного.")
                : (original with { CategoryId = categoryId }, original, null);
        }

        if (end <= start || end - start > TimeSpan.FromDays(1))
            return (null, null, "Кінець має бути пізніше за початок, а тривалість — не більше доби.");
        // An event that has already begun may keep its start, e.g. when it is extended.
        if (start != original.Start && start < now)
            return (null, null, $"Час {Format(start)} уже минув.");
        if (end <= now)
            return (null, null, $"Час {Format(end)} уже минув.");

        var conflicts = (await calendar.GetAsync(start, end, ct)).Where(e => e.Id != id).ToList();
        return conflicts.Count > 0
            ? (null, null, BusyText(conflicts))
            : (original with { Start = start, End = end, CategoryId = categoryId }, original, null);
    }

    private async Task<CalendarEvent?> FindEventAsync(string id, CancellationToken ct) =>
        (await calendar.GetAsync(DateTime.MinValue, DateTime.MaxValue, ct)).FirstOrDefault(e => e.Id == id);

    private static string BusyText(IEnumerable<CalendarEvent> conflicts) =>
        $"Час зайнятий: {string.Join("; ", conflicts.Select(e => $"{e.Title} ({Format(e.Start)}–{e.End:HH:mm})"))}.";

    private static ModuleResult Busy(IEnumerable<CalendarEvent> conflicts) => ModuleResult.Fail(BusyText(conflicts));

    /// <summary>Reminders of the event keep their distance to its start.</summary>
    private async Task MoveRemindersAsync(CalendarEvent moved, TimeSpan shift, IModuleContext ctx, CancellationToken ct)
    {
        if (shift == TimeSpan.Zero)
            return;

        var listed = await ctx.CallModuleAsync(ModuleIds.Alarm, "list_reminders", new JsonObject(), ct);
        if (!listed.Success || JsonNode.Parse(listed.Content) is not JsonArray reminders)
            return;

        var times = reminders
            .Where(r => r?["EventId"]?.GetValue<string>() == moved.Id)
            .Select(r => r!["At"]!.GetValue<DateTime>())
            .ToList();
        if (times.Count == 0)
            return;

        await ctx.CallModuleAsync(ModuleIds.Alarm, "delete_reminder", new JsonObject { ["event_id"] = moved.Id }, ct);
        foreach (var at in times)
            await AddReminderAsync(moved, (int)(moved.Start - (at + shift)).TotalMinutes, ctx, ct);
    }

    private async Task<ModuleResult> DeleteEventAsync(JsonObject args, IModuleContext ctx, CancellationToken ct)
    {
        var id = args.RequiredString("event_id");
        if (!await calendar.RemoveAsync(id, ct))
            return ModuleResult.Fail($"Подію {id} не знайдено.");

        await ctx.CallModuleAsync(ModuleIds.Alarm, "delete_reminder", new JsonObject { ["event_id"] = id }, ct);
        return ModuleResult.Ok($"Подію {id} видалено.");
    }

    private async Task<ModuleResult> FindFreeSlotAsync(JsonObject args, CancellationToken ct)
    {
        var minutes = args.OptionalInt("duration_minutes") ?? 0;
        if (minutes <= 0)
            return ModuleResult.Fail("Тривалість має бути додатною.");

        var from = args.RequiredDateTime("date_from").Date;
        var to = args.RequiredDateTime("date_to").Date;
        if (to < from || (to - from).TotalDays > MaxRangeDays)
            return ModuleResult.Fail("Некоректний період пошуку.");

        var part = Enum.TryParse<DayPart>(args.OptionalString("time_of_day"), ignoreCase: true, out var parsed) ? parsed : DayPart.Any;
        TimeSpan? notBefore = null;
        if (args.OptionalString("not_before") is { } text)
        {
            if (!TimeOnly.TryParseExact(text, "HH:mm", out var time))
                return ModuleResult.Fail($"Некоректний час: {text}. Формат: HH:mm.");
            notBefore = time.ToTimeSpan();
        }

        var events = await calendar.GetAsync(from, to.AddDays(1), ct);
        var slots = FreeSlotFinder.Find(
            events, DateOnly.FromDateTime(from), DateOnly.FromDateTime(to),
            TimeSpan.FromMinutes(minutes), part, clock.GetLocalNow().DateTime, notBefore: notBefore);

        return slots.Count == 0
            ? ModuleResult.Ok("Вільних вікон у цьому періоді немає.")
            : Result(slots.Select(s => new { start = Format(s.Start), end = Format(s.End), day = s.Start.DayOfWeek.ToString() }));
    }
}
