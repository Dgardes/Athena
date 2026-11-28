using System.Text.Json.Nodes;
using Athena_Core.Core;
using static Athena_Core.Modules.ToolSupport;

namespace Athena_Core.Modules.Calendar;

/// <summary>An event as entered in a form. A null id means a new event.</summary>
/// <param name="ReminderMinutes">How long before the start to remind; 0 for no reminder.</param>
public sealed record EventDraft(
    string? Id,
    string Title,
    DateTime Start,
    DateTime End,
    IReadOnlyList<string> Participants,
    int ReminderMinutes = 0,
    string? CategoryId = null,
    string? Description = null,
    TaskPriority Priority = TaskPriority.Normal,
    bool Done = false);

/// <summary>
/// Manual changes made by the user. They go through the same module as the assistant's,
/// without the model. The user may record past events and overlaps; the assistant may not.
/// </summary>
public interface ICalendarEditor
{
    /// <returns>Null when saved, otherwise what is wrong.</returns>
    Task<string?> SaveAsync(EventDraft draft, CancellationToken ct = default);

    Task<string?> DeleteAsync(string eventId, CancellationToken ct = default);

    /// <summary>Minutes before the start at which the event's reminder fires, or 0.</summary>
    Task<int> ReminderMinutesAsync(CalendarEvent calendarEvent, CancellationToken ct = default);
}

public sealed class CalendarEditor(ICalendarProvider calendar, IModuleContext modules, TimeProvider clock) : ICalendarEditor
{
    public async Task<string?> SaveAsync(EventDraft draft, CancellationToken ct = default)
    {
        var title = draft.Title.Trim();
        if (title.Length == 0)
            return "Вкажіть назву події.";
        if (draft.End <= draft.Start || draft.End - draft.Start > TimeSpan.FromDays(1))
            return "Кінець має бути пізніше за початок, а тривалість — не більше доби.";

        var previous = draft.Id is null
            ? null
            : (await calendar.GetAsync(DateTime.MinValue, DateTime.MaxValue, ct)).FirstOrDefault(e => e.Id == draft.Id);
        var calendarEvent = new CalendarEvent(draft.Id ?? NewId(), title, draft.Start, draft.End, draft.Participants)
        {
            CategoryId = draft.CategoryId,
            Description = string.IsNullOrWhiteSpace(draft.Description) ? null : draft.Description.Trim(),
            Priority = draft.Priority,
            Done = draft.Done,
            StatusChangedAt = previous is not null && previous.Done == draft.Done
                ? previous.StatusChangedAt
                : clock.GetLocalNow()
        };
        if (draft.Id is null)
            await calendar.AddAsync(calendarEvent, ct);
        else
            await calendar.UpdateAsync(calendarEvent, ct);

        await ReplaceReminderAsync(calendarEvent, draft.ReminderMinutes, ct);
        return null;
    }

    public async Task<string?> DeleteAsync(string eventId, CancellationToken ct = default)
    {
        if (!await calendar.RemoveAsync(eventId, ct))
            return "Подію вже видалено.";

        await DeleteRemindersAsync(eventId, ct);
        return null;
    }

    public async Task<int> ReminderMinutesAsync(CalendarEvent calendarEvent, CancellationToken ct = default)
    {
        var listed = await modules.CallModuleAsync(ModuleIds.Alarm, "list_reminders", new JsonObject(), ct);
        if (!listed.Success || JsonNode.Parse(listed.Content) is not JsonArray reminders)
            return 0;

        var at = reminders
            .Where(r => r?["EventId"]?.GetValue<string>() == calendarEvent.Id)
            .Select(r => r!["At"]!.GetValue<DateTime>())
            .FirstOrDefault();
        return at == default ? 0 : Math.Max(0, (int)(calendarEvent.Start - at).TotalMinutes);
    }

    private async Task ReplaceReminderAsync(CalendarEvent calendarEvent, int minutesBefore, CancellationToken ct)
    {
        await DeleteRemindersAsync(calendarEvent.Id, ct);
        var at = calendarEvent.Start.AddMinutes(-minutesBefore);
        if (minutesBefore <= 0 || at <= clock.GetLocalNow().DateTime)
            return;

        await modules.CallModuleAsync(ModuleIds.Alarm, "set_reminder", new JsonObject
        {
            ["text"] = $"{calendarEvent.Title} о {calendarEvent.Start:HH:mm}",
            ["at"] = Format(at),
            ["event_id"] = calendarEvent.Id
        }, ct);
    }

    /// <summary>The call fails when there is nothing to delete, which is fine here.</summary>
    private Task DeleteRemindersAsync(string eventId, CancellationToken ct) =>
        modules.CallModuleAsync(ModuleIds.Alarm, "delete_reminder", new JsonObject { ["event_id"] = eventId }, ct);
}
