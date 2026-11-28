using Athena_Core.Core;
using Athena_Core.Modules;
using Athena_Core.Modules.Calendar;

namespace Athena_Tests;

public class TaskTests
{
    private static CalendarEvent Past(string id, TaskPriority priority = TaskPriority.Normal, bool done = false) =>
        new(id, $"Задача {id}", TestHost.Now.AddDays(-2), TestHost.Now.AddDays(-2).AddHours(1), [])
        {
            Priority = priority,
            Done = done,
            StatusChangedAt = done ? new DateTimeOffset(TestHost.Now.AddHours(-3)) : null
        };

    [Fact]
    public async Task NothingIsDeletedByDefaultAndHighPriorityWaitsForTheBriefing()
    {
        await using var host = await TestHost.CreateAsync();
        var calendar = host.Get<ICalendarProvider>();
        var cleanup = host.Get<TaskCleanup>();
        await calendar.AddAsync(Past("plain"));
        await calendar.AddAsync(Past("high", TaskPriority.High));
        await calendar.AddAsync(Past("done", done: true));
        Assert.Equal(0, await cleanup.RunAsync());

        // Done three hours ago: gone after an hour, kept for a day.
        await host.Get<ITaskSettings>().SetAsync(new(AutoDelete.Never, AutoDelete.Day));
        Assert.Equal(0, await cleanup.RunAsync());
        await host.Get<ITaskSettings>().SetAsync(new(AutoDelete.Never, AutoDelete.Hour));
        Assert.Equal(1, await cleanup.RunAsync());

        await host.Get<ITaskSettings>().SetAsync(new(AutoDelete.Day, AutoDelete.Never));
        await cleanup.RunAsync();
        var left = (await calendar.GetAsync(DateTime.MinValue, DateTime.MaxValue)).Select(e => e.Id).ToList();
        Assert.DoesNotContain("plain", left);
        Assert.Contains("high", left);
    }

    [Fact]
    public async Task ReopenedTaskIsNotDeletedAtOnce()
    {
        await using var host = await TestHost.CreateAsync();
        var calendar = host.Get<ICalendarProvider>();
        await calendar.AddAsync(Past("again", done: true));

        await host.ExecuteAsync(ModuleIds.Calendar, "update_task", """{"event_id":"again","done":false}""");
        var due = await host.Get<TaskCleanup>().DueAsync(new(AutoDelete.Hour, AutoDelete.Never));

        Assert.DoesNotContain(due, e => e.Id == "again");
    }

    [Fact]
    public async Task ManualEditKeepsWhenTheTaskWasMarked()
    {
        await using var host = await TestHost.CreateAsync();
        var calendar = host.Get<ICalendarProvider>();
        await calendar.AddAsync(Past("kept", done: true));
        var before = Past("kept", done: true);

        await host.Get<ICalendarEditor>().SaveAsync(new EventDraft(
            "kept", "Нова назва", before.Start, before.End, [], Priority: TaskPriority.Low, Done: true));

        var after = (await calendar.GetAsync(before.Start, before.End)).Single(e => e.Id == "kept");
        Assert.Equal(before.StatusChangedAt, after.StatusChangedAt);
        Assert.Equal(TaskPriority.Low, after.Priority);
    }

    [Fact]
    public async Task BriefingComesOnceADayBeforeTheFirstMessage()
    {
        await using var host = await TestHost.CreateAsync();
        var chat = host.Get<ChatService>();
        await host.Get<ICalendarProvider>().AddAsync(Past("report", TaskPriority.High));
        await host.Get<ICalendarProvider>().AddAsync(Past("minor"));
        host.Llm.Reply("Добре.").Reply("Гаразд.");

        await chat.SendAsync("Привіт");
        await chat.SendAsync("Ще раз");

        var task = Assert.Single(chat.Entries, e => e.Choices is not null);
        Assert.Contains("Задача report", task.Text);
        Assert.True(chat.Entries.ToList().IndexOf(task) < chat.Entries.ToList().FindIndex(e => e.Text == "Привіт"));
        // A typed answer is understood: the model is told which event was meant.
        Assert.Contains("report", host.Llm.Requests[0].SystemPrompt);
        Assert.False(await chat.BriefAsync());
    }

    [Fact]
    public async Task ChoicesFollowTheAutonomySettings()
    {
        await using var host = await TestHost.CreateAsync();
        var chat = host.Get<ChatService>();
        var calendar = host.Get<ICalendarProvider>();
        var settings = host.Get<IAutonomySettings>();
        await calendar.AddAsync(Past("report", TaskPriority.High));
        await chat.BriefAsync();

        ChatEntry Task() => chat.Entries.Single(e => e.Choices is not null);
        async Task<CalendarEvent> Report() =>
            (await calendar.GetAsync(DateTime.MinValue, DateTime.MaxValue)).Single(e => e.Id == "report");
        ChatChoice Choice(ChatChoiceKind kind) => Task().Choices!.First(c => c.Kind == kind);

        // "Replies only": nothing changes and the buttons stay.
        await settings.SetPresetAsync(AutonomyPreset.RepliesOnly);
        await chat.ChooseAsync(Task(), Choice(ChatChoiceKind.Done));
        Assert.False((await Report()).Done);
        Assert.NotNull(Task());

        // Rescheduling offers free times; another time is typed by the user.
        await settings.SetPresetAsync(AutonomyPreset.AlwaysAsk);
        await chat.ChooseAsync(Task(), Choice(ChatChoiceKind.Reschedule));
        Assert.Equal(3, Task().Choices!.Count(c => c.Kind == ChatChoiceKind.MoveTo));
        Assert.StartsWith("Перенеси «Задача report»", await chat.ChooseAsync(Task(), Choice(ChatChoiceKind.OtherTime)));

        // "Always ask": a proposal first.
        var time = Choice(ChatChoiceKind.MoveTo).Start;
        await chat.ChooseAsync(Task(), Choice(ChatChoiceKind.MoveTo));
        Assert.NotNull(chat.ProposalId);
        Assert.NotEqual(time, (await Report()).Start);
        await chat.ConfirmAsync(true);
        Assert.Equal(time, (await Report()).Start);
        Assert.DoesNotContain(chat.Entries, e => e.Choices is not null);
    }

    [Fact]
    public async Task AutonomousChoiceCanBeUndone()
    {
        await using var host = await TestHost.CreateAsync();
        var chat = host.Get<ChatService>();
        var calendar = host.Get<ICalendarProvider>();
        await host.Get<IAutonomySettings>().SetPresetAsync(AutonomyPreset.Autonomous);
        await calendar.AddAsync(Past("report", TaskPriority.High));
        await chat.BriefAsync();
        var entry = chat.Entries.Single(e => e.Choices is not null);

        await chat.ChooseAsync(entry, entry.Choices!.Single(c => c.Kind == ChatChoiceKind.Delete));
        Assert.Empty(await calendar.GetAsync(TestHost.Now.AddDays(-2), TestHost.Now.AddDays(-2).AddHours(1)).ContinueWith(
            t => t.Result.Where(e => e.Id == "report").ToList()));

        await chat.UndoAsync(chat.Entries[^1]);
        Assert.Contains(await calendar.GetAsync(DateTime.MinValue, DateTime.MaxValue), e => e.Id == "report");
    }
}
