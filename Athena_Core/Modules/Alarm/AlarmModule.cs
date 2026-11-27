using System.Text.Json.Nodes;
using Athena_Core.Core;
using static Athena_Core.Modules.ToolSupport;

namespace Athena_Core.Modules.Alarm;

/// <summary>Reminders; delivery goes through the client's notification service.</summary>
public sealed class AlarmModule(IStorageProvider storage, INotificationService notifications, TimeProvider clock)
    : IChangingModule, IReminderMonitor
{
    private const string Prefix = "reminders/";

    public string Id => ModuleIds.Alarm;

    public string Name => "Alarm";

    public IReadOnlyList<ToolDefinition> GetTools() =>
    [
        Tool("set_reminder",
            "Поставити нагадування на конкретний час.",
            ("text", Text("Про що нагадати"), true),
            ("at", Text("Коли, yyyy-MM-ddTHH:mm"), true))
            with { Label = "створення нагадування" },
        Tool("list_reminders", "Список активних нагадувань.") with { Label = "читання нагадувань" },
        Tool("delete_reminder",
            "Видалити нагадування. Ідентифікатор береться з list_reminders.",
            ("reminder_id", Text("Ідентифікатор нагадування"), true))
            with { Label = "видалення нагадування" }
    ];

    public Task<ModuleResult> ExecuteAsync(string toolName, JsonObject parameters, IModuleContext ctx, CancellationToken ct = default) =>
        toolName switch
        {
            "set_reminder" => SetAsync(parameters, ct),
            "list_reminders" => ListAsync(ct),
            "delete_reminder" => DeleteAsync(parameters, ct),
            _ => Task.FromResult(ModuleResult.Fail($"Невідомий інструмент: {toolName}"))
        };

    public ActionKind? GetActionKind(string toolName) =>
        toolName is "set_reminder" or "delete_reminder" ? ActionKind.Reminder : null;

    public async Task<ModuleResult> DescribeAsync(
        string toolName, JsonObject parameters, IReadOnlyList<PendingAction> earlier, CancellationToken ct = default)
    {
        if (toolName == "set_reminder")
        {
            var text = parameters.RequiredString("text");
            var at = parameters.RequiredDateTime("at");
            return at <= clock.GetLocalNow().DateTime
                ? ModuleResult.Fail($"Час {Format(at)} уже минув.")
                : ModuleResult.Ok($"нагадування «{text}» на {Show(at)}");
        }

        var id = parameters.OptionalString("reminder_id");
        var reminder = (await GetActiveAsync(ct)).FirstOrDefault(r => r.Id == id);
        return reminder is null
            ? ModuleResult.Fail("Нагадування не знайдено.")
            : ModuleResult.Ok($"видалити нагадування «{reminder.Text}» ({Show(reminder.At)})");
    }

    private static string Show(DateTime at) => at.ToString("dd.MM HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    public Task<IReadOnlyList<Reminder>> GetActiveAsync(CancellationToken ct = default) =>
        storage.QueryAsync<Reminder>(Prefix, r => !r.Delivered, ct);

    public async Task<int> DeliverDueAsync(CancellationToken ct = default)
    {
        var now = clock.GetLocalNow().DateTime;
        var due = (await GetActiveAsync(ct)).Where(r => r.At <= now).OrderBy(r => r.At).ToList();
        foreach (var reminder in due)
        {
            await notifications.NotifyAsync($"Нагадування: {reminder.Text}", ct);
            await storage.SetAsync(Prefix + reminder.Id, reminder with { Delivered = true }, ct);
        }

        return due.Count;
    }

    private async Task<ModuleResult> SetAsync(JsonObject args, CancellationToken ct)
    {
        var text = args.RequiredString("text");
        var at = args.RequiredDateTime("at");
        if (at <= clock.GetLocalNow().DateTime)
            return ModuleResult.Fail($"Час {Format(at)} уже минув.");

        // event_id is passed only by the calendar module, so it is not part of the public schema.
        var reminder = new Reminder(NewId(), text, at, EventId: args.OptionalString("event_id"));
        await storage.SetAsync(Prefix + reminder.Id, reminder, ct);
        return Result(reminder);
    }

    private async Task<ModuleResult> ListAsync(CancellationToken ct) =>
        Result((await GetActiveAsync(ct)).OrderBy(r => r.At));

    private async Task<ModuleResult> DeleteAsync(JsonObject args, CancellationToken ct)
    {
        var id = args.OptionalString("reminder_id");
        var eventId = args.OptionalString("event_id");
        var matches = await storage.QueryAsync<Reminder>(
            Prefix, r => r.Id == id || (eventId is not null && r.EventId == eventId), ct);
        if (matches.Count == 0)
            return ModuleResult.Fail("Нагадування не знайдено.");

        foreach (var reminder in matches)
            await storage.DeleteAsync(Prefix + reminder.Id, ct);
        return ModuleResult.Ok($"Видалено нагадувань: {matches.Count}.");
    }
}
