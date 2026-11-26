using Athena_Core.Core;

namespace Athena_Core.Modules.Calendar;

public enum DayPart { Any, Morning, Afternoon, Evening }

public sealed record TimeSlot(DateTime Start, DateTime End);

public static class FreeSlotFinder
{
    private static readonly TimeSpan Step = TimeSpan.FromMinutes(30);

    public static (TimeSpan From, TimeSpan To) Bounds(DayPart part) => part switch
    {
        DayPart.Morning => (TimeSpan.FromHours(8), TimeSpan.FromHours(12)),
        DayPart.Afternoon => (TimeSpan.FromHours(12), TimeSpan.FromHours(17)),
        DayPart.Evening => (TimeSpan.FromHours(17), TimeSpan.FromHours(22)),
        _ => (TimeSpan.FromHours(9), TimeSpan.FromHours(21))
    };

    /// <summary>The earliest free slot of every day in the range, at most <paramref name="maxSlots"/> days.</summary>
    public static IReadOnlyList<TimeSlot> Find(
        IReadOnlyList<CalendarEvent> events,
        DateOnly from,
        DateOnly to,
        TimeSpan duration,
        DayPart part,
        DateTime now,
        int maxSlots = 5,
        TimeSpan? notBefore = null)
    {
        var slots = new List<TimeSlot>();
        if (duration <= TimeSpan.Zero)
            return slots;

        var (open, close) = Bounds(part);
        if (notBefore > open)
            open = notBefore.Value;

        for (var day = from; day <= to && slots.Count < maxSlots; day = day.AddDays(1))
        {
            var date = day.ToDateTime(TimeOnly.MinValue);
            for (var start = date + open; start + duration <= date + close; start += Step)
            {
                var end = start + duration;
                if (start < now || events.Any(e => e.Start < end && e.End > start))
                    continue;

                slots.Add(new TimeSlot(start, end));
                break;
            }
        }

        return slots;
    }
}
