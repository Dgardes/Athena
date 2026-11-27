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
    TimeProvider clock)
{
    private const string FailureText = "Не вдалося отримати відповідь моделі. Перевірте з’єднання та спробуйте ще раз.";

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
    }

    public async Task DeleteAsync(string id, CancellationToken ct = default)
    {
        await store.DeleteAsync(id, ct);
        if (_current?.Id == id)
            StartNew();
    }

    public Task SendAsync(string text, CancellationToken ct = default)
    {
        _entries.Add(new ChatEntry(ChatEntryKind.User, text));
        return AnswerToAsync(text, ct);
    }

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
