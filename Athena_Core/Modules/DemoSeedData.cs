using Athena_Core.Core;
using Athena_Core.Modules.Calendar;
using Athena_Core.Modules.People;

namespace Athena_Core.Modules;

/// <summary>One event of the demo schedule.</summary>
public sealed record DemoEvent(string Title, DateTime Start, DateTime End, string CategoryId, string[] Participants);

/// <summary>
/// Predictable data for the defence demo (docs/Демо_вимоги.md), relative to day X.
/// The people and episodes are the same as in SeedData; the schedule is built so that
/// day X has a gym evening and the evening of X+3 is the next free one.
/// </summary>
public sealed class DemoSeedData(
    IStorageProvider storage, ICalendarProvider calendar, TimeProvider clock,
    ICategoryStore categories, IAutonomySettings autonomy)
{
    public const string Study = "Пари в коледжі";
    public const string Work = "Робота";
    public const string Gym = "Спортзал";

    /// <summary>
    /// Only in the demo: stated as a lower limit, so that "earlier" means 18:00 rather than any free time.
    /// SeedData keeps "після 18:00" for the experiment.
    /// </summary>
    private static List<string> VadymPreferences =>
        ["зустрічі з ним — не раніше 18:00", "зустрічі з ним зазвичай тривають 1 годину"];

    /// <summary>Fills an empty database; marks it as seeded so SeedData adds nothing.</summary>
    public async Task SeedAsync(DateOnly dayX, CancellationToken ct = default)
    {
        await categories.EnsureDefaultsAsync(ct);

        var people = new PeopleModule(storage, calendar, clock, new UserContextStore(storage, clock));
        foreach (var person in SeedData.People())
            await people.SaveAsync(person.Id == "p-vadym" ? person with { Preferences = VadymPreferences } : person, ct);

        var index = 0;
        foreach (var e in Schedule(dayX))
        {
            await calendar.AddAsync(new CalendarEvent($"demo{++index:D2}", e.Title, e.Start, e.End, e.Participants)
            {
                CategoryId = e.CategoryId
            }, ct);
        }

        var dayStart = dayX.ToDateTime(TimeOnly.MinValue);
        foreach (var (daysAgo, user, assistant) in SeedData.Episodes())
            await people.StoreEpisodeAsync(new Episode(dayStart.AddDays(-daysAgo).AddHours(12), user, assistant), ct);

        await autonomy.SetAsync(ActionKind.SavePerson, StoredAutonomySettings.Default(ActionKind.SavePerson), ct);
        await autonomy.SetAsync(ActionKind.CreateEvent, AutonomyMode.Auto, ct);
        await autonomy.SetAsync(ActionKind.MoveEvent, AutonomyMode.Ask, ct);
        await autonomy.SetAsync(ActionKind.DeleteEvent, AutonomyMode.Ask, ct);
        await autonomy.SetAsync(ActionKind.Reminder, StoredAutonomySettings.Default(ActionKind.Reminder), ct);

        await storage.SetAsync(SeedData.MarkerKey, true, ct);
        await storage.SetAsync(SeedData.CategorizedKey, true, ct);
    }

    /// <summary>First day of the schedule: Monday of the week of day X.</summary>
    public static DateOnly FirstDay(DateOnly dayX) => dayX.AddDays(-(((int)dayX.DayOfWeek + 6) % 7));

    /// <summary>Work days of the 2/2 cycle: X−1 and X are days off, X+1 and X+2 work, and so on.</summary>
    public static bool IsWorkDay(DateOnly day, DateOnly dayX) =>
        (((day.DayNumber - dayX.DayNumber) % 4) + 4) % 4 is 1 or 2;

    /// <summary>Monday of the week of X to Sunday of the next week, ordered by start.</summary>
    public static IReadOnlyList<DemoEvent> Schedule(DateOnly dayX)
    {
        var events = new List<DemoEvent>();
        var first = FirstDay(dayX);
        for (var day = first; day < first.AddDays(14); day = day.AddDays(1))
        {
            if (day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
                events.Add(At(day, "07:00", "14:00", Study, "cat-study"));
            if (IsWorkDay(day, dayX))
                events.Add(At(day, "17:00", "21:00", Work, "cat-work"));
        }

        events.Add(At(dayX, "17:00", "19:00", Gym, "cat-hobby"));
        // Other days off, never X or X+3: X+4 and X+7 always fall within the two weeks.
        events.Add(At(dayX.AddDays(4), "18:00", "19:30", "Англійська мова", "cat-study"));
        events.Add(At(dayX.AddDays(7), "19:00", "21:00", "Настільні ігри", "cat-hobby", "Андрій Шевченко"));

        return events.OrderBy(e => e.Start).ToList();
    }

    private static DemoEvent At(DateOnly day, string from, string to, string title, string category, params string[] participants) =>
        new(title, day.ToDateTime(TimeOnly.Parse(from)), day.ToDateTime(TimeOnly.Parse(to)), category, participants);
}
