using System.Globalization;
using System.Text.Json.Nodes;

namespace Athena_Core.Core;

/// <summary>
/// The conversation on screen: sending, confirming, undoing, retrying and keeping the history.
/// One call at a time; clients block their controls while it runs.
/// </summary>
public sealed class ChatService(
    AthenaAgent agent,
    SessionManager session,
    ChatSessionStore store,
    SettingsCommands commands,
    Router router,
    ITaskBriefing briefing,
    IStorageProvider storage,
    TimeProvider clock)
{
    private const string FailureText = "Не вдалося отримати відповідь моделі. Перевірте з’єднання та спробуйте ще раз.";
    private const string BriefingKey = "meta/briefing";
    private const string BriefingTitle = "Прострочені задачі";

    /// <summary>The message whose button led to the waiting proposal.</summary>
    private ChatEntry? _choosing;

    private ChatSession? _current;
    private readonly List<ChatEntry> _entries = [];

    public IReadOnlyList<ChatEntry> Entries => _entries;

    /// <summary>Null while nothing has been written in a new conversation.</summary>
    public string? SessionId => _current?.Id;

    /// <summary>True while a request is being answered; the conversation must not be replaced then.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>The proposal that waits for "yes" or "no" under the last message.</summary>
    public string? ProposalId { get; private set; }

    /// <summary>Raised as soon as the user's message is shown, before the model answers.</summary>
    public event Action? Changed;

    public void StartNew()
    {
        // The running request still works with this conversation.
        if (IsBusy)
            throw new InvalidOperationException("Дочекайтеся відповіді на попереднє повідомлення.");

        _current = null;
        _entries.Clear();
        ProposalId = null;
        _choosing = null;
        session.Reset();
    }

    public async Task OpenAsync(string id, CancellationToken ct = default)
    {
        if (await store.GetAsync(id, ct) is not { } found)
            return;

        StartNew();
        _current = found;
        _entries.AddRange(found.Entries);
        foreach (var message in ChatSessionStore.ToHistory(found.Entries))
            session.Add(message);
        // So that "undo everything" in a reopened conversation still knows what it changed.
        foreach (var entry in found.Entries)
            session.AddChange(entry.ChangeId);
    }

    public async Task DeleteAsync(string id, CancellationToken ct = default)
    {
        await store.DeleteAsync(id, ct);
        if (_current?.Id == id)
            StartNew();
    }

    public async Task SendAsync(string text, CancellationToken ct = default)
    {
        // The first message of a day is preceded by what became overdue meanwhile.
        await BriefAsync(ct);
        _entries.Add(new ChatEntry(ChatEntryKind.User, text));
        await AnswerToAsync(text, ct);
    }

    /// <summary>
    /// Starts talking about overdue tasks of high priority, at most once a day. No model call:
    /// the program words it, calmly.
    /// </summary>
    /// <returns>True when messages were added.</returns>
    public async Task<bool> BriefAsync(CancellationToken ct = default)
    {
        var today = clock.GetLocalNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (IsBusy || await storage.GetAsync<string>(BriefingKey, ct) == today)
            return false;

        var overdue = await briefing.OverdueAsync(ct);
        if (overdue.Count == 0)
            return false;

        await storage.SetAsync(BriefingKey, today, ct);
        _current ??= store.Create(BriefingTitle);
        _entries.Add(new ChatEntry(ChatEntryKind.Assistant,
            "Є прострочені задачі з високим пріоритетом. Якщо щось уже зроблено, позначте це; для решти оберіть, що зробити."));
        foreach (var task in overdue)
        {
            _entries.Add(new ChatEntry(ChatEntryKind.Assistant, $"«{task.Title}» — {Show(task.Start)}–{task.End:HH:mm}")
            {
                Choices =
                [
                    new ChatChoice("Виконано", ChatChoiceKind.Done, task.Id),
                    new ChatChoice("Перенести", ChatChoiceKind.Reschedule, task.Id),
                    new ChatChoice("Видалити", ChatChoiceKind.Delete, task.Id),
                    new ChatChoice("Нічого не робити", ChatChoiceKind.Ignore, task.Id)
                ]
            });
        }

        // So that a typed answer is understood too.
        session.Notes.Add("Користувачу показано прострочені задачі: " + string.Join("; ",
            overdue.Select(t => $"«{t.Title}» (event_id {t.Id}, {Show(t.Start)})")) + ".");
        await SaveAsync(ct);
        return true;
    }

    /// <summary>A button under a message.</summary>
    /// <returns>Text to put into the input field for the user to finish, or null.</returns>
    public async Task<string?> ChooseAsync(ChatEntry entry, ChatChoice choice, CancellationToken ct = default)
    {
        var index = _entries.IndexOf(entry);
        if (index < 0 || IsBusy)
            return null;

        IsBusy = true;
        try
        {
            var name = Quoted(entry.Text);
            switch (choice.Kind)
            {
                case ChatChoiceKind.OtherTime:
                    return $"Перенеси {name} на ";
                case ChatChoiceKind.Ignore:
                    _entries[index] = entry with { Choices = null };
                    _entries.Add(new ChatEntry(ChatEntryKind.Notice, $"Гаразд, {name} лишається як є."));
                    break;
                case ChatChoiceKind.Reschedule:
                    var starts = await briefing.SuggestStartsAsync(choice.EventId, ct);
                    List<ChatChoice> times =
                    [
                        .. starts.Select(s => new ChatChoice(Show(s), ChatChoiceKind.MoveTo, choice.EventId, s)),
                        new ChatChoice("Інший час", ChatChoiceKind.OtherTime, choice.EventId),
                        new ChatChoice("Нічого не робити", ChatChoiceKind.Ignore, choice.EventId)
                    ];
                    _entries[index] = entry with { Choices = times };
                    break;
                default:
                    await PerformAsync(index, entry, choice, ct);
                    break;
            }

            await SaveAsync(ct);
            return null;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task PerformAsync(int index, ChatEntry entry, ChatChoice choice, CancellationToken ct)
    {
        var arguments = new JsonObject { ["event_id"] = choice.EventId };
        var tool = "delete_event";
        if (choice.Kind == ChatChoiceKind.Done)
        {
            tool = "update_task";
            arguments["done"] = true;
        }
        else if (choice.Kind == ChatChoiceKind.MoveTo)
        {
            tool = "move_event";
            arguments["start"] = choice.Start!.Value.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);
        }

        var response = await agent.PerformChosenAsync(tool, arguments, ct);
        Add(response);
        // The buttons go once something happened; while a proposal waits or after a refusal they stay.
        _choosing = response.ProposalId is null ? null : entry;
        if (response.ChangeId is not null)
            _entries[index] = entry with { Choices = null };
    }

    private static string Show(DateTime time) => time.ToString("ddd dd.MM, HH:mm", Ukrainian);

    /// <summary>The «name» a briefing line starts with.</summary>
    private static string Quoted(string text)
    {
        var end = text.LastIndexOf('»');
        return end < 0 ? "це" : text[..(end + 1)];
    }

    private static readonly CultureInfo Ukrainian = CultureInfo.GetCultureInfo("uk-UA");

    /// <summary>Sends the failed request again without repeating the user's message.</summary>
    public Task RetryAsync(ChatEntry failure, CancellationToken ct = default)
    {
        if (failure.RetryText is not { } text || !_entries.Remove(failure))
            return Task.CompletedTask;

        return AnswerToAsync(text, ct);
    }

    /// <summary>The "Так" and "Ні" buttons.</summary>
    public async Task ConfirmAsync(bool confirmed, CancellationToken ct = default)
    {
        if (ProposalId is not { } proposalId)
            return;

        ProposalId = null;
        IsBusy = true;
        try
        {
            var response = await agent.AnswerProposalAsync(proposalId, confirmed, ct);
            if (response is null)
                _entries.Add(new ChatEntry(ChatEntryKind.Notice, "Ця пропозиція вже неактуальна."));
            else
                Add(response);
            if (confirmed && response is not null && _choosing is { } source && _entries.IndexOf(source) is var at and >= 0)
                _entries[at] = source with { Choices = null };
            _choosing = null;
            await SaveAsync(ct);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task UndoAsync(ChatEntry entry, CancellationToken ct = default)
    {
        if (entry.ChangeId is not { } changeId)
            return;

        var result = await agent.UndoAsync(changeId, ct);
        var index = _entries.IndexOf(entry);
        // A refused undo keeps the button: it may work after newer changes are undone.
        if (result.Success && index >= 0)
            _entries[index] = entry with { ChangeId = null };
        _entries.Add(new ChatEntry(ChatEntryKind.Notice, result.Message));
        await SaveAsync(ct);
    }

    private async Task AnswerToAsync(string text, CancellationToken ct)
    {
        // Any new message answers or drops an earlier proposal, so its buttons go away.
        ProposalId = null;
        _current ??= store.Create(text);
        await SaveAsync(ct);
        Changed?.Invoke();

        IsBusy = true;
        try
        {
            if (await commands.TryHandleAsync(text, ct) is { } reply)
                _entries.Add(new ChatEntry(ChatEntryKind.Assistant, reply));
            else
                Add(await agent.HandleAsync(new UserRequest(text, clock.GetLocalNow()), ct));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var partial = ex as LLMException;
            var done = partial?.ChangeId is null ? "" : $"\nДо збою вже виконано: {string.Join("; ", partial.Performed)}";
            _entries.Add(new ChatEntry(ChatEntryKind.Notice, FailureText + done)
            {
                Details = ex.Message,
                ChangeId = partial?.ChangeId,
                // Repeating a request that already changed something could do it twice.
                RetryText = partial?.ChangeId is null ? text : null
            });
        }
        finally
        {
            IsBusy = false;
        }

        await SaveAsync(ct);
    }

    private void Add(AssistantResponse response)
    {
        var details = string.Join('\n', response.ToolInvocations.Select(t =>
            $"• {router.LabelOf(t.ToolName)} ({t.ToolName}): {(t.Success ? "виконано" : "помилка")}"));
        _entries.Add(new ChatEntry(ChatEntryKind.Assistant, response.Text)
        {
            Details = details.Length > 0 ? details : null,
            ChangeId = response.ChangeId
        });
        ProposalId = response.ProposalId;

        // Changes the assistant undid on request lose their "Скасувати" button, as after pressing it.
        for (var i = 0; i < _entries.Count; i++)
        {
            if (_entries[i].ChangeId is { } id && !session.ChangeIds.Contains(id))
                _entries[i] = _entries[i] with { ChangeId = null };
        }
    }

    private async Task SaveAsync(CancellationToken ct)
    {
        if (_current is null)
            return;

        // Pinning happens outside this service, so the stored flag wins.
        var pinned = (await store.GetAsync(_current.Id, ct))?.Pinned ?? false;
        _current = _current with { Entries = [.. _entries], UpdatedAt = clock.GetLocalNow(), Pinned = pinned };
        await store.SaveAsync(_current, ct);
    }
}
