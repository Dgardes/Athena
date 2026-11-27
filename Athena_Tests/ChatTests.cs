using Athena_Core.Core;
using Athena_Core.Modules.Calendar;

namespace Athena_Tests;

public class ChatTests
{
    [Fact]
    public async Task SessionsAreKeptPinnedReopenedAndDeleted()
    {
        await using var host = await TestHost.CreateAsync();
        var chat = host.Get<ChatService>();
        var store = host.Get<ChatSessionStore>();
        host.Llm.Reply("Перша відповідь.").Reply("Друга відповідь.").Reply("Продовжую.");

        await chat.SendAsync("Перше питання");
        var first = chat.SessionId!;
        chat.StartNew();
        await chat.SendAsync("Друге питання");
        await store.SetPinnedAsync(first, true);

        Assert.Equal(["Перше питання", "Друге питання"], (await store.ListAsync()).Select(s => s.Title));

        await chat.OpenAsync(first);
        Assert.Equal(2, chat.Entries.Count);
        await chat.SendAsync("Що я питав?");

        // The reopened conversation is what the model sees, and the pin survives new messages.
        Assert.Equal(["Перше питання", "Перша відповідь.", "Що я питав?"],
            host.Llm.Requests[^1].History.Select(m => m.Text));
        Assert.True((await store.GetAsync(first))!.Pinned);

        await chat.DeleteAsync(first);
        Assert.Null(chat.SessionId);
        Assert.Empty(chat.Entries);
        Assert.Single(await store.ListAsync());
    }

    [Fact]
    public async Task FailedRequestCanBeRetriedWithoutRepeatingTheQuestion()
    {
        await using var host = await TestHost.CreateAsync();
        var chat = host.Get<ChatService>();
        host.Llm.Fail().Reply("Тепер вдалося.");

        await chat.SendAsync("Питання");
        var failure = chat.Entries[^1];
        Assert.Equal("Питання", failure.RetryText);

        await chat.RetryAsync(failure);

        Assert.Equal(["Питання", "Тепер вдалося."], chat.Entries.Select(e => e.Text));
    }

    [Fact]
    public async Task ConfirmationAndUndoWorkThroughTheService()
    {
        await using var host = await TestHost.CreateAsync();
        var chat = host.Get<ChatService>();
        await host.Get<IAutonomySettings>().SetAsync(ActionKind.SavePerson, AutonomyMode.Ask);
        host.Llm.Call("save_person", """{"name":"Петро Гук"}""").Reply("");

        await chat.SendAsync("Додай Петра Гука");
        Assert.NotNull(chat.ProposalId);
        await chat.ConfirmAsync(true);
        Assert.Null(chat.ProposalId);

        var performed = chat.Entries[^1];
        Assert.Contains("save_person", performed.Details);
        await chat.UndoAsync(performed);
        Assert.Contains("Скасовано", chat.Entries[^1].Text);
        Assert.Null(chat.Entries[^2].ChangeId);
    }

    [Fact]
    public async Task ConversationCannotBeReplacedWhileItIsBeingAnswered()
    {
        await using var host = await TestHost.CreateAsync();
        var chat = host.Get<ChatService>();
        host.Llm.Reply("Відповідь.");
        var refused = false;
        // Raised while the request is still being prepared, before the model is asked.
        chat.Changed += () => Assert.False(chat.IsBusy);
        host.Llm.OnRequest = () => refused = Record.Exception(chat.StartNew) is InvalidOperationException;

        await chat.SendAsync("Питання");

        Assert.True(refused);
        Assert.False(chat.IsBusy);
        Assert.Equal(2, chat.Entries.Count);
    }

    [Fact]
    public async Task ManualEventsAreValidatedAndKeepTheirReminder()
    {
        await using var host = await TestHost.CreateAsync();
        var editor = host.Get<ICalendarEditor>();
        var calendar = host.Get<ICalendarProvider>();
        var start = TestHost.Now.AddDays(1).Date.AddHours(22);

        Assert.NotNull(await editor.SaveAsync(new EventDraft(null, "  ", start, start.AddHours(1), [])));
        Assert.NotNull(await editor.SaveAsync(new EventDraft(null, "Кіно", start, start, [])));
        Assert.Null(await editor.SaveAsync(new EventDraft(null, "Кіно", start, start.AddHours(1), ["Оля"], 30)));

        var saved = (await calendar.GetAsync(start, start.AddHours(1))).Single();
        Assert.Equal(30, await editor.ReminderMinutesAsync(saved));

        Assert.Null(await editor.SaveAsync(new EventDraft(saved.Id, "Кіно", start.AddDays(1), start.AddDays(1).AddHours(2), [], 0)));
        var moved = (await calendar.GetAsync(start.AddDays(1), start.AddDays(2))).Single(e => e.Id == saved.Id);
        Assert.Equal(0, await editor.ReminderMinutesAsync(moved));

        Assert.Null(await editor.DeleteAsync(saved.Id));
        Assert.NotNull(await editor.DeleteAsync(saved.Id));
    }
}
