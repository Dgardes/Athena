using Athena_Core.Core;

namespace Athena_Core.Modules.Calendar;

/// <summary>Calendar kept in local storage; a Google Calendar provider could replace it.</summary>
public sealed class LocalCalendarProvider(IStorageProvider storage) : ICalendarProvider
{
    private const string Prefix = "events/";

    public Task AddAsync(CalendarEvent calendarEvent, CancellationToken ct = default) =>
        storage.SetAsync(Prefix + calendarEvent.Id, calendarEvent, ct);

    public Task UpdateAsync(CalendarEvent calendarEvent, CancellationToken ct = default) =>
        storage.SetAsync(Prefix + calendarEvent.Id, calendarEvent, ct);

    public async Task<IReadOnlyList<CalendarEvent>> GetAsync(DateTime from, DateTime to, CancellationToken ct = default)
    {
        var events = await storage.QueryAsync<CalendarEvent>(Prefix, e => e.Start < to && e.End > from, ct);
        return events.OrderBy(e => e.Start).ToList();
    }

    public async Task<bool> RemoveAsync(string eventId, CancellationToken ct = default)
    {
        if (await storage.GetAsync<CalendarEvent>(Prefix + eventId, ct) is null)
            return false;

        await storage.DeleteAsync(Prefix + eventId, ct);
        return true;
    }
}
