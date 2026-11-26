using Athena_Core.Core;
using Athena_Core.Modules;
using Athena_Core.Modules.Alarm;

namespace Athena_Tests;

public class AgentLoopTests
{
    private const string VadymMeeting =
        """{"title":"Зустріч із Вадимом","start":"2026-11-26T20:00","duration_minutes":60,"participants":["Вадим"]}""";

    private static Task<IReadOnlyList<CalendarEvent>> EventsOnThursdayEvening(TestHost host) =>
        host.Get<ICalendarProvider>().GetAsync(new DateTime(2026, 11, 26, 20, 0, 0), new DateTime(2026, 11, 26, 21, 0, 0));

    [Fact]
    public async Task ToolCallIsExecutedAndItsResultReturnsToTheModel()
    {
        await using var host = await TestHost.CreateAsync();
        host.Llm.Call("create_event", VadymMeeting).Reply("Зустріч призначено.");

        var response = await host.AskAsync("Признач зустріч із Вадимом цього тижня");

        Assert.Equal("Зустріч призначено.", response.Text);
        Assert.Equal(2, response.ModelCalls);
        Assert.Equal(30, response.Usage.Total);
        var invocation = Assert.Single(response.ToolInvocations);
        Assert.True(invocation.Success, invocation.Result);
        Assert.Equal(ModuleIds.Calendar, invocation.ModuleId);

        var created = Assert.Single(await EventsOnThursdayEvening(host));
        Assert.Equal("Вадим Коваленко", Assert.Single(created.Participants));
        var reminder = Assert.Single(await host.Get<AlarmModule>().GetActiveAsync());
        Assert.Equal(new DateTime(2026, 11, 26, 19, 0, 0), reminder.At);
        Assert.Equal(created.Id, reminder.EventId);

        var toolMessage = host.Llm.Requests[1].History[^1];
        Assert.Equal(ChatRole.Tool, toolMessage.Role);
        Assert.True(Assert.Single(toolMessage.ToolResults!).Success);
    }

    [Fact]
    public async Task LoopStopsAfterTheLimitOfModelCalls()
    {
        await using var host = await TestHost.CreateAsync();
        for (var i = 0; i < AthenaAgent.MaxModelCalls; i++)
            host.Llm.Call("list_reminders", "{}");

        var response = await host.AskAsync("Покажи нагадування");

        Assert.Equal(AthenaAgent.MaxModelCalls, response.ModelCalls);
        Assert.Contains("ліміт", response.Text);
    }

    [Fact]
    public async Task UnknownToolAndBadArgumentsAreReportedToTheModel()
    {
        await using var host = await TestHost.CreateAsync();
        host.Llm.Call("fly_to_moon", "{}").Call("create_event", """{"title":"x","start":"колись"}""").Reply("Не вийшло.");

        var response = await host.AskAsync("Зроби щось");

        Assert.Equal(2, response.ToolInvocations.Count);
        Assert.All(response.ToolInvocations, i => Assert.False(i.Success));
    }

    [Fact]
    public async Task FailedModelCallLeavesNoTraceInTheSession()
    {
        await using var host = await TestHost.CreateAsync();
        host.Llm.Call("list_reminders", "{}").Fail();

        await Assert.ThrowsAsync<LLMException>(() => host.AskAsync("Покажи нагадування"));

        Assert.Empty(host.Get<SessionManager>().History);
    }

    [Fact]
    public async Task BusyTimeIsRejectedAndDeletingAnEventRemovesItsReminder()
    {
        await using var host = await TestHost.CreateAsync();
        Assert.True((await host.ExecuteAsync(ModuleIds.Calendar, "create_event", VadymMeeting)).Success);

        var overlapping = await host.ExecuteAsync(ModuleIds.Calendar, "create_event",
            """{"title":"Інша","start":"2026-11-26T20:30","duration_minutes":30}""");
        Assert.False(overlapping.Success);
        Assert.Contains("зайнятий", overlapping.Content);

        var created = Assert.Single(await EventsOnThursdayEvening(host));
        Assert.True((await host.ExecuteAsync(ModuleIds.Calendar, "delete_event", $$"""{"event_id":"{{created.Id}}"}""")).Success);
        Assert.Empty(await host.Get<AlarmModule>().GetActiveAsync());
    }

    [Fact]
    public async Task DueReminderIsDeliveredOnce()
    {
        await using var host = await TestHost.CreateAsync();
        var alarm = host.Get<AlarmModule>();
        await host.Get<IStorageProvider>().SetAsync("reminders/r1",
            new Reminder("r1", "випити води", TestHost.Now.AddMinutes(-1)));

        Assert.Equal(1, await alarm.DeliverDueAsync());
        Assert.Equal(0, await alarm.DeliverDueAsync());
        Assert.Contains("випити води", Assert.Single(host.Notifications.Messages));
    }
}
