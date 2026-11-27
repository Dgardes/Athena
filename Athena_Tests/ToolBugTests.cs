using Athena_Core.Core;
using Athena_Core.Modules;
using Athena_Core.Modules.Alarm;

namespace Athena_Tests;

/// <summary>Regressions for the failures found while testing the UI.</summary>
public class ToolBugTests
{
    // Thursday 26.11: seed06 10:00–13:00 is in progress, seed07 14:00–15:00, seed08 17:00–20:00.
    private static readonly DateTime Midday = new(2026, 11, 26, 11, 0, 0);

    private static async Task<CalendarEvent> EventAsync(TestHost host, string id) =>
        (await host.Get<ICalendarProvider>().GetAsync(DateTime.MinValue, DateTime.MaxValue)).Single(e => e.Id == id);

    [Theory]
    [InlineData("*")]
    [InlineData("люди")]
    public async Task EmptySearchIsNotAnErrorAndReportsTheSizeOfTheBase(string query)
    {
        await using var host = await TestHost.CreateAsync();

        var result = await host.ExecuteAsync(ModuleIds.People, "find_person", $$"""{"query":"{{query}}"}""");

        Assert.True(result.Success);
        Assert.Contains("\"totalPeople\":7", result.Content);
    }

    [Fact]
    public async Task ListPeopleGivesTheCountAndNames()
    {
        await using var host = await TestHost.CreateAsync();

        var result = await host.ExecuteAsync(ModuleIds.People, "list_people", "{}");

        Assert.True(result.Success);
        Assert.Contains("\"count\":7", result.Content);
        Assert.Contains("Вадим Коваленко", result.Content);
        Assert.Contains("Олена Мельник", result.Content);
    }

    [Fact]
    public async Task EventInProgressCanBeExtended()
    {
        await using var host = await TestHost.CreateAsync(now: Midday);

        var result = await host.ExecuteAsync(ModuleIds.Calendar, "move_event",
            """{"event_id":"seed06","end":"2026-11-26T13:30"}""");

        Assert.True(result.Success, result.Content);
        Assert.Equal(new DateTime(2026, 11, 26, 13, 30, 0), (await EventAsync(host, "seed06")).End);
    }

    [Fact]
    public async Task RefusedMoveLeavesTheEventAsItWas()
    {
        await using var host = await TestHost.CreateAsync(now: Midday);
        var before = await EventAsync(host, "seed07");

        var busy = await host.ExecuteAsync(ModuleIds.Calendar, "move_event",
            """{"event_id":"seed07","start":"2026-11-26T17:30"}""");
        var past = await host.ExecuteAsync(ModuleIds.Calendar, "move_event",
            """{"event_id":"seed07","start":"2026-11-26T09:00"}""");

        Assert.False(busy.Success);
        Assert.False(past.Success);
        Assert.Equal(before.Start, (await EventAsync(host, "seed07")).Start);
    }

    [Fact]
    public async Task MovedEventTakesItsReminderAlong()
    {
        await using var host = await TestHost.CreateAsync(now: Midday);
        await host.ExecuteAsync(ModuleIds.Calendar, "create_event",
            """{"title":"Дзвінок","start":"2026-11-26T21:00","duration_minutes":30}""");
        var id = (await host.Get<ICalendarProvider>().GetAsync(Midday, Midday.AddDays(1))).Single(e => e.Title == "Дзвінок").Id;

        await host.ExecuteAsync(ModuleIds.Calendar, "move_event", $$"""{"event_id":"{{id}}","start":"2026-11-26T22:00"}""");

        var reminder = Assert.Single(await host.Get<AlarmModule>().GetActiveAsync(), r => r.EventId == id);
        Assert.Equal(new DateTime(2026, 11, 26, 21, 0, 0), reminder.At);
        Assert.Equal("Дзвінок о 22:00", reminder.Text);
    }
}
