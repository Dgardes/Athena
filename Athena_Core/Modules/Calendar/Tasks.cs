using Athena_Core.Core;

namespace Athena_Core.Modules.Calendar;

/// <summary>Deletes finished and overdue events as the user's settings say. Not part of the change log.</summary>
public sealed class TaskCleanup(
    ICalendarProvider calendar, ICalendarEditor editor, ITaskSettings settings, TimeProvider clock)
{
    /// <summary>The events these settings would delete now.</summary>
    public async Task<IReadOnlyList<CalendarEvent>> DueAsync(TaskCleanupSettings chosen, CancellationToken ct = default)
    {
        var now = clock.GetLocalNow().DateTime;

        bool Due(CalendarEvent e)
        {
            var changed = e.StatusChangedAt?.LocalDateTime;
            if (e.Done)
                return chosen.Done.Delay() is { } kept && now - (changed ?? e.End) >= kept;

            // An unfinished task of high priority waits for the user's answer to the briefing.
            if (e.Priority == TaskPriority.High || chosen.Overdue.Delay() is not { } delay)
                return false;

            // One just recorded or reopened gets the same time as one that has just ended.
            var since = changed > e.End ? changed.Value : e.End;
            return now - since >= delay;
        }

        return (await calendar.GetAsync(DateTime.MinValue, DateTime.MaxValue, ct)).Where(Due).ToList();
    }

    /// <returns>How many events were deleted.</returns>
    public async Task<int> RunAsync(CancellationToken ct = default)
    {
        var due = await DueAsync(await settings.GetAsync(ct), ct);
        foreach (var calendarEvent in due)
            await editor.DeleteAsync(calendarEvent.Id, ct);
        return due.Count;
    }
}

public sealed class TaskBriefing(ICalendarProvider calendar, TimeProvider clock) : ITaskBriefing
{
    private const int Suggestions = 3;
    private const int SearchDays = 7;

    public async Task<IReadOnlyList<CalendarEvent>> OverdueAsync(CancellationToken ct = default)
    {
        var now = clock.GetLocalNow().DateTime;
        return (await calendar.GetAsync(DateTime.MinValue, DateTime.MaxValue, ct))
            .Where(e => e.Priority == TaskPriority.High && !e.Done && e.End <= now)
            .ToList();
    }

    public async Task<IReadOnlyList<DateTime>> SuggestStartsAsync(string eventId, CancellationToken ct = default)
    {
        var all = await calendar.GetAsync(DateTime.MinValue, DateTime.MaxValue, ct);
        if (all.FirstOrDefault(e => e.Id == eventId) is not { } task)
            return [];

        var now = clock.GetLocalNow().DateTime;
        var today = DateOnly.FromDateTime(now);
        return FreeSlotFinder
            .Find(all.Where(e => e.Id != eventId).ToList(), today, today.AddDays(SearchDays),
                task.End - task.Start, DayPart.Any, now)
            .Take(Suggestions)
            .Select(slot => slot.Start)
            .ToList();
    }
}
