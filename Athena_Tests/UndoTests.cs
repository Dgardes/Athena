using Athena_Core.Core;
using Athena_Core.Modules.Alarm;
using Athena_Core.Modules.People;

namespace Athena_Tests;

public class UndoTests
{
    private const string NewEvent = """{"title":"Дзвінок","start":"2026-11-26T21:00","duration_minutes":30}""";

    private static async Task<IReadOnlyList<CalendarEvent>> EventsAsync(TestHost host) =>
        await host.Get<ICalendarProvider>().GetAsync(DateTime.MinValue, DateTime.MaxValue);

    private static Task<UndoResult> UndoAsync(TestHost host, AssistantResponse response) =>
        host.Get<AthenaAgent>().UndoAsync(response.ChangeId!);

    [Fact]
    public async Task UndoRemovesTheEventItsReminderAndTheEpisode()
    {
        await using var host = await TestHost.CreateAsync();
        host.Llm.Call("create_event", NewEvent).Reply("Призначила дзвінок.");
        var response = await host.AskAsync("Признач дзвінок о 21");
        var reminders = (await host.Get<AlarmModule>().GetActiveAsync()).Count;

        var result = await UndoAsync(host, response);

        Assert.True(result.Success, result.Message);
        Assert.Contains("нова подія «Дзвінок»", result.Message);
        Assert.DoesNotContain(await EventsAsync(host), e => e.Title == "Дзвінок");
        Assert.Equal(reminders - 1, (await host.Get<AlarmModule>().GetActiveAsync()).Count);
        var memory = await host.Get<IMemoryService>().GetRelevantContextAsync("дзвінок");
        Assert.DoesNotContain(memory.Episodes, e => e.Contains("Призначила дзвінок"));
    }

    [Fact]
    public async Task UndoBringsBackADeletedEvent()
    {
        await using var host = await TestHost.CreateAsync();
        host.Llm.Call("delete_event", """{"event_id":"seed08"}""").Reply("");
        await host.AskAsync("Видали футбол");
        var confirmed = await host.AskAsync("так");

        await UndoAsync(host, confirmed);

        Assert.Contains(await EventsAsync(host), e => e.Id == "seed08");
    }

    [Fact]
    public async Task UndoRestoresThePreviousValueAndOnlyOnce()
    {
        await using var host = await TestHost.CreateAsync();
        host.Llm.Call("add_person_fact", """{"name":"Олена","fact":"любить зелений чай"}""").Reply("Записала.");
        var response = await host.AskAsync("Олена любить зелений чай");

        Assert.True((await UndoAsync(host, response)).Success);
        Assert.False((await UndoAsync(host, response)).Success);

        var olena = (await host.Get<IPeopleDirectory>().GetAllAsync()).Single(p => p.Name == "Олена Мельник");
        Assert.Equal(3, olena.Preferences.Count);
    }

    [Fact]
    public async Task OlderChangeIsNotUndoneOverANewerOne()
    {
        await using var host = await TestHost.CreateAsync();
        host.Llm.Call("add_person_fact", """{"name":"Олена","fact":"факт один"}""").Reply("1")
            .Call("add_person_fact", """{"name":"Олена","fact":"факт два"}""").Reply("2");
        var first = await host.AskAsync("Запиши перше");
        var second = await host.AskAsync("Запиши друге");

        Assert.False((await UndoAsync(host, first)).Success);
        Assert.True((await UndoAsync(host, second)).Success);
        Assert.True((await UndoAsync(host, first)).Success);
    }

    [Fact]
    public async Task ReadingOrFailedActionsOfferNoUndo()
    {
        await using var host = await TestHost.CreateAsync();
        host.Llm.Call("list_people", "{}").Reply("Сім.")
            .Call("delete_reminder", """{"reminder_id":"nope"}""").Reply("Не вийшло.");

        Assert.Null((await host.AskAsync("Скільки людей?")).ChangeId);
        Assert.Null((await host.AskAsync("Видали нагадування")).ChangeId);
        Assert.Empty(await host.Get<ChangeLog>().GetAllAsync());
    }

    [Fact]
    public async Task ChangesMadeBeforeAModelFailureAreLoggedAndUndoable()
    {
        await using var host = await TestHost.CreateAsync();
        host.Llm.Call("create_event", NewEvent).Fail();

        var error = await Assert.ThrowsAsync<LLMException>(() => host.AskAsync("Признач дзвінок о 21"));

        Assert.NotNull(error.ChangeId);
        Assert.Contains("Дзвінок", Assert.Single(error.Performed));
        Assert.True((await host.Get<AthenaAgent>().UndoLastAsync()).Success);
        Assert.DoesNotContain(await EventsAsync(host), e => e.Title == "Дзвінок");
    }

    [Fact]
    public async Task ModelLearnsAboutTheUndo()
    {
        await using var host = await TestHost.CreateAsync();
        host.Llm.Call("create_event", NewEvent).Reply("Готово.").Reply("Дзвінка немає.");
        await UndoAsync(host, await host.AskAsync("Признач дзвінок о 21"));

        await host.AskAsync("Коли дзвінок?");

        Assert.Contains("Користувач скасував зміни", host.Llm.Requests[^1].SystemPrompt);
    }
}
