using System.Globalization;
using System.Text.Json.Nodes;
using Athena_Core.Core;
using static Athena_Core.Modules.ToolSupport;

namespace Athena_Core.Modules.Calendar;

/// <summary>Events and free-time search. Uses People and Alarm only through the module context.</summary>
public sealed class CalendarModule(ICalendarProvider calendar, TimeProvider clock) : IChangingModule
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
            ("reminder_minutes_before", Integer("За скільки хвилин нагадати (типово 60, 0 — без нагадування)"), false))
            with { Label = "створення події" },
        Tool("get_events",
            "Отримати події за період (включно).",
            ("date_from", Text("Перша дата, yyyy-MM-dd"), true),
            ("date_to", Text("Остання дата, yyyy-MM-dd; типово та сама, що date_from"), false))
            with { Label = "читання календаря" },
        Tool("move_event",
            "Перенести або подовжити наявну подію. Ідентифікатор береться з get_events. " +
            "Для перенесення завжди використовуй цей інструмент, а не видалення й створення заново. " +
            "Коли зсуваєш кілька подій уперед, починай з найпізнішої.",
            ("event_id", Text("Ідентифікатор події"), true),
            ("start", Text("Новий початок, yyyy-MM-ddTHH:mm; без нього початок не змінюється"), false),
            ("end", Text("Новий кінець, yyyy-MM-ddTHH:mm; без нього тривалість не змінюється"), false))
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

    public Task<ModuleResult> ExecuteAsync(string toolName, JsonObject parameters, IModuleContext ctx, CancellationToken ct = default) =>
        toolName switch
        {
            "create_event" => CreateEventAsync(parameters, ctx, ct),
            "get_events" => GetEventsAsync(parameters, ct),
            "move_event" => MoveEventAsync(parameters, ctx, ct),
            "delete_event" => DeleteEventAsync(parameters, ctx, ct),
            "find_free_slot" => FindFreeSlotAsync(parameters, ct),
            _ => Task.FromResult(ModuleResult.Fail($"Невідомий інструмент: {toolName}"))
        };

    public ActionKind? GetActionKind(string toolName) => toolName switch
    {
        "create_event" => ActionKind.CreateEvent,
        "move_event" => ActionKind.MoveEvent,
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
            return ModuleResult.Ok($"нова подія «{title}»: {Show(start, end)}{with}");
        }

        var id = parameters.RequiredString("event_id");
        var original = await FindEventAsync(id, ct);
        if (original is null)
            return ModuleResult.Fail($"Подію {id} не знайдено.");
        if (toolName == "delete_event")
            return ModuleResult.Ok($"видалити подію «{original.Title}» ({Show(original.Start, original.End)})");

        var (moved, _, error) = await PlanMoveAsync(parameters, ct);
        if (error is not null && earlier.Count == 0)
            return ModuleResult.Fail(error);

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

        var participants = new List<string>();
        foreach (var name in args.StringList("participants"))
            participants.Add(await ResolveNameAsync(name, ctx, ct));

        var calendarEvent = new CalendarEvent(NewId(), title, start, end, participants);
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
        return Result(events);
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

        if (start == original.Start && end == original.End)
            return (null, null, "Новий час не відрізняється від поточного.");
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
            : (original with { Start = start, End = end }, original, null);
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
