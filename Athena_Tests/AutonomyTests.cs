using Athena_Core.Core;
using Athena_Core.Modules.People;

namespace Athena_Tests;

public class AutonomyTests
{
    private const string Delete = """{"event_id":"seed08"}""";

    private static async Task<bool> HasEventAsync(TestHost host, string id) =>
        (await host.Get<ICalendarProvider>().GetAsync(DateTime.MinValue, DateTime.MaxValue)).Any(e => e.Id == id);

    [Fact]
    public async Task ByDefaultOnlyDeletingAsks()
    {
        await using var host = await TestHost.CreateAsync();
        var settings = host.Get<IAutonomySettings>();

        foreach (var kind in Enum.GetValues<ActionKind>())
        {
            var expected = kind == ActionKind.DeleteEvent ? AutonomyMode.Ask : AutonomyMode.Auto;
            Assert.Equal(expected, await settings.GetAsync(kind));
        }
    }

    [Fact]
    public async Task PersonIsSavedAtOnceByDefault()
    {
        await using var host = await TestHost.CreateAsync();
        host.Llm.Call("save_person", """{"name":"Петро Сидоренко"}""").Reply("Записала.");

        var response = await host.AskAsync("Запиши Петра Сидоренка");

        Assert.Equal("Записала.", response.Text);
        Assert.Contains(await host.Get<IPeopleDirectory>().GetAllAsync(), p => p.Name == "Петро Сидоренко");
    }

    [Fact]
    public async Task EventIsDeletedOnlyAfterYes()
    {
        await using var host = await TestHost.CreateAsync();
        host.Llm.Call("delete_event", Delete).Reply("");

        var proposal = await host.AskAsync("Видали футбол");

        Assert.Contains("видалити подію «Футбол з Андрієм»", proposal.Text);
        Assert.True(await HasEventAsync(host, "seed08"));

        await host.AskAsync("так");

        Assert.False(await HasEventAsync(host, "seed08"));
    }

    [Fact]
    public async Task SettingChangedByCommandIsUsed()
    {
        await using var host = await TestHost.CreateAsync();
        var commands = host.Get<SettingsCommands>();

        Assert.Contains("delete-event", await commands.TryHandleAsync("/set delete-event auto"));
        Assert.Null(await commands.TryHandleAsync("видали футбол"));
        host.Llm.Call("delete_event", Delete).Reply("Видалено.");
        await host.AskAsync("Видали футбол");

        Assert.False(await HasEventAsync(host, "seed08"));
    }

    [Fact]
    public async Task NewEventWaitsWhenSetToAsk()
    {
        await using var host = await TestHost.CreateAsync();
        await host.Get<IAutonomySettings>().SetAsync(ActionKind.CreateEvent, AutonomyMode.Ask);
        host.Llm.Call("create_event", """{"title":"Дзвінок","start":"2026-11-26T21:00","duration_minutes":30}""").Reply("");

        var proposal = await host.AskAsync("Признач дзвінок о 21");

        Assert.Contains("нова подія «Дзвінок»: 26.11 21:00–21:30", proposal.Text);
        Assert.DoesNotContain(
            await host.Get<ICalendarProvider>().GetAsync(DateTime.MinValue, DateTime.MaxValue), e => e.Title == "Дзвінок");
    }

    [Fact]
    public async Task FailedModelCallAlsoDropsTheProposal()
    {
        await using var host = await TestHost.CreateAsync();
        host.Llm.Call("delete_event", Delete).Reply("").Fail().Reply("Що саме?");
        await host.AskAsync("Видали футбол");
        await Assert.ThrowsAsync<LLMException>(() => host.AskAsync("а що в мене в суботу?"));

        await host.AskAsync("так");

        Assert.True(await HasEventAsync(host, "seed08"));
    }
}
