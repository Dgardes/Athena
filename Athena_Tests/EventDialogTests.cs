using Athena_Core.Core;
using Athena_Core.Modules;
using Athena_Core.Modules.Calendar;
using Athena_Core.Modules.People;

namespace Athena_Tests;

public class EventDialogTests
{
    [Fact]
    public async Task DescriptionAndDistantRemindersAreKept()
    {
        await using var host = await TestHost.CreateAsync();
        var editor = host.Get<ICalendarEditor>();
        var calendar = host.Get<ICalendarProvider>();
        var start = TestHost.Now.Date.AddDays(45).AddHours(12);

        Assert.Null(await editor.SaveAsync(new EventDraft(
            null, "День народження", start, start.AddHours(1), [], 30 * 24 * 60, Description: "  Замовити подарунок ")));

        var saved = (await calendar.GetAsync(start, start.AddHours(1))).Single();
        Assert.Equal("Замовити подарунок", saved.Description);
        Assert.Equal(30 * 24 * 60, await editor.ReminderMinutesAsync(saved));

        var listed = await host.ExecuteAsync(ModuleIds.Calendar, "get_events", $$"""{"date_from":"{{start:yyyy-MM-dd}}"}""");
        Assert.Contains("Замовити подарунок", listed.Content);
    }

    [Fact]
    public async Task ParticipantsAreSuggestedByNameAndNickname()
    {
        await using var host = await TestHost.CreateAsync();
        var people = await host.Get<IPeopleDirectory>().GetAllAsync();

        Assert.Equal("Наталія Гончар", PeopleBrowser.Suggest(people, "мам", [], 5)[0].Name);
        // A word that starts with the text goes before a match in the middle of a word.
        Assert.Equal("Андрій Шевченко", PeopleBrowser.Suggest(people, "ан", [], 5)[0].Name);
        Assert.Empty(PeopleBrowser.Suggest(people, "мам", ["Наталія Гончар"], 5));
        Assert.Empty(PeopleBrowser.Suggest(people, "  ", [], 5));
    }

    [Fact]
    public async Task OldTestEventsGetCategoriesOnceAndChosenOnesStay()
    {
        await using var host = await TestHost.CreateAsync();
        var calendar = host.Get<ICalendarProvider>();
        var storage = host.Get<IStorageProvider>();

        // As a database seeded by an earlier version: no categories on the events, no marker.
        foreach (var calendarEvent in await calendar.GetAsync(DateTime.MinValue, DateTime.MaxValue))
            await calendar.UpdateAsync(calendarEvent with { CategoryId = null });
        var chosen = (await calendar.GetAsync(DateTime.MinValue, DateTime.MaxValue)).First(e => e.Title == "Робота");
        await calendar.UpdateAsync(chosen with { CategoryId = "cat-hobby" });
        await calendar.AddAsync(new CalendarEvent("own", "Робота", TestHost.Now, TestHost.Now.AddHours(1), []));
        await storage.DeleteAsync("meta/seed-categories");

        await host.Get<SeedData>().EnsureSeededAsync();

        var events = await calendar.GetAsync(DateTime.MinValue, DateTime.MaxValue);
        Assert.Equal("cat-hobby", events.Single(e => e.Id == chosen.Id).CategoryId);
        Assert.Null(events.Single(e => e.Id == "own").CategoryId);
        Assert.All(events.Where(e => e.Title == "Поїздка до мами"), e => Assert.Equal("cat-meeting", e.CategoryId));
        Assert.All(events.Where(e => e.Title.StartsWith("Консультація")), e => Assert.Equal("cat-study", e.CategoryId));
    }
}
