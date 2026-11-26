using Athena_Core.Core;
using Athena_Core.Modules.Calendar;

namespace Athena_Tests;

public class FreeSlotFinderTests
{
    private static readonly DateOnly Thursday = new(2026, 11, 26);

    private static CalendarEvent Busy(int day, int fromHour, int toHour) =>
        new($"e{day}-{fromHour}", "busy", new DateTime(2026, 11, day, fromHour, 0, 0), new DateTime(2026, 11, day, toHour, 0, 0), []);

    private static IReadOnlyList<TimeSlot> Find(
        IReadOnlyList<CalendarEvent> events, DateOnly to, int minutes, DayPart part, DateTime? now = null) =>
        FreeSlotFinder.Find(events, Thursday, to, TimeSpan.FromMinutes(minutes), part, now ?? new DateTime(2026, 11, 26, 9, 0, 0));

    [Fact]
    public void EveningSlotStartsAfterBusyTime()
    {
        var slot = Assert.Single(Find([Busy(26, 17, 20)], Thursday, 60, DayPart.Evening));

        Assert.Equal(new DateTime(2026, 11, 26, 20, 0, 0), slot.Start);
        Assert.Equal(new DateTime(2026, 11, 26, 21, 0, 0), slot.End);
    }

    [Fact]
    public void FullDayIsSkipped()
    {
        var slots = Find([Busy(26, 17, 22)], Thursday.AddDays(1), 60, DayPart.Evening);

        Assert.Equal(new DateTime(2026, 11, 27, 17, 0, 0), Assert.Single(slots).Start);
    }

    [Fact]
    public void PastTimeIsNotOffered()
    {
        var slots = Find([], Thursday, 30, DayPart.Any, new DateTime(2026, 11, 26, 14, 10, 0));

        Assert.Equal(new DateTime(2026, 11, 26, 14, 30, 0), Assert.Single(slots).Start);
    }

    [Fact]
    public void NoSlotWhenDurationDoesNotFit()
    {
        Assert.Empty(Find([], Thursday, 6 * 60, DayPart.Evening));
    }

    [Fact]
    public void NotBeforeNarrowsTheDayPart()
    {
        var slots = FreeSlotFinder.Find(
            [], Thursday, Thursday, TimeSpan.FromHours(1), DayPart.Evening,
            new DateTime(2026, 11, 26, 9, 0, 0), notBefore: TimeSpan.FromHours(18));

        Assert.Equal(new DateTime(2026, 11, 26, 18, 0, 0), Assert.Single(slots).Start);
    }
}
