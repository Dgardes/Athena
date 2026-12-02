using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Athena_Core.Core;

/// <summary>
/// Main loop: model → tool call → module → result → model → answer.
/// Knows only interfaces.
/// </summary>
public sealed class AthenaAgent(
    ILLMProvider llm,
    IMemoryService memory,
    IModuleContext moduleContext,
    Router router,
    SessionManager session,
    MemoryInjector injector,
    IAutonomySettings autonomy,
    ChangeLog changes,
    MemorySwitch memorySwitch,
    LLMSettings settings,
    TimeProvider clock)
{
    public const int MaxModelCalls = 6;

    private const string Forbidden = "Користувач заборонив такі зміни в налаштуваннях самостійності.";

    private static readonly JsonSerializerOptions LogJson = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<AssistantResponse> HandleAsync(UserRequest request, CancellationToken ct = default)
    {
        var timer = Stopwatch.StartNew();

        // Only a plain "yes" or "no" answers the proposal; anything else drops it,
        // also when this turn later fails.
        var waiting = session.Pending;
        session.Propose([]);
        if (waiting.Count > 0 && ConfirmationReply.Parse(request.Text) is { } confirmed)
            return await ResolvePendingAsync(request, waiting, confirmed, timer, ct);

        var proposals = new List<PendingAction>();
        // Changes that could not be proposed when the model asked; checked again once the request is complete.
        var deferred = new List<ToolCall>();
        // Changes to be done at once that another change blocked; a proposal may still free them.
        var blockedNow = new List<ToolCall>();
        var emptyRetried = false;
        var performed = new List<string>();
        var invocations = new List<ToolInvocation>();
        var failures = new ToolFailures(router);
        var usage = TokenUsage.Zero;
        var retryDelay = TimeSpan.Zero;
        var modelCalls = 0;
        string? answer = null;

        var systemPrompt = await injector.BuildSystemPromptAsync(request.Text, ct);
        session.Trim();
        var checkpoint = session.History.Count;
        session.Add(new ChatMessage(ChatRole.User, request.Text));
        if (session.Notes.Count > 0)
            systemPrompt += $"\nВ цій розмові:\n{string.Join('\n', session.Notes.Select(n => $"- {n}"))}\n";

        var recording = changes.Begin();
        try
        {
            while (answer is null && modelCalls < MaxModelCalls)
            {
                var response = await llm.SendAsync(systemPrompt, session.History, router.Tools, settings, ct);
                modelCalls++;
                usage += response.Usage;
                retryDelay += response.RetryDelay;

                var calls = response.Message.ToolCalls;
                if (calls is null || calls.Count == 0)
                {
                    var text = response.Message.Text?.Trim() ?? "";
                    // An empty answer is normal after a proposal (the program shows it); otherwise ask once more.
                    if (text.Length == 0 && proposals.Count == 0 && deferred.Count == 0)
                    {
                        if (!emptyRetried)
                        {
                            emptyRetried = true;
                            continue;
                        }

                        text = performed.Count > 0
                            ? $"Модель не дала текстової відповіді, але дії виконано: {string.Join("; ", performed)}."
                            : "Модель двічі поспіль повернула порожню відповідь, тому нічого не змінено. " +
                              "Спробуйте надіслати запит ще раз або сформулювати його інакше.";
                    }

                    session.Add(response.Message with { Text = text });
                    answer = text;
                    break;
                }

                session.Add(response.Message);
                var results = new ToolResult?[calls.Count];
                var blocked = new Dictionary<int, ModuleResult>();
                for (var i = 0; i < calls.Count; i++)
                {
                    var call = calls[i];
                    AutonomyMode? mode = router.ActionKindOf(call.Name) is { } kind ? await autonomy.GetAsync(kind, ct) : null;
                    if (mode == AutonomyMode.Off)
                    {
                        failures.Track(call, false, Forbidden);
                        results[i] = Failed(new ToolResult(call.Id, call.Name, false, Forbidden));
                        continue;
                    }

                    if (mode == AutonomyMode.Ask)
                    {
                        var proposed = await ProposeAsync(call, proposals, deferred, ct);
                        failures.Track(call, proposed.Success, proposed.Content);
                        results[i] = proposed.Success ? proposed : Failed(proposed);
                        continue;
                    }

                    var result = await PerformAsync(call.Name, call.Arguments, performed, ct);
                    if (!result.Success && result.Blocked)
                    {
                        blocked[i] = result;
                        continue;
                    }

                    results[i] = Completed(call, result, invocations, failures);
                }

                // The calls of one answer have no order the model meant: a change blocked by another
                // (e.g. a time it is about to free) is tried again after the rest.
                for (var progress = blocked.Count > 0; progress;)
                {
                    progress = false;
                    foreach (var i in blocked.Keys.ToList())
                    {
                        var result = await PerformAsync(calls[i].Name, calls[i].Arguments, performed, ct);
                        blocked[i] = result;
                        if (result.Success)
                        {
                            progress = true;
                            blocked.Remove(i);
                            results[i] = Completed(calls[i], result, invocations, failures);
                        }
                    }
                }

                // Changes that block each other (e.g. two events swap places) never get unblocked one
                // at a time, so they are checked and done as a whole.
                var group = blocked.Keys.ToList();
                if (await FitTogetherAsync([.. group.Select(i => AsPending(calls[i]))], [], ct) is not null)
                {
                    var outcomes = await PerformTogetherAsync([.. group.Select(i => AsPending(calls[i]))], performed, ct);
                    for (var k = 0; k < group.Count; k++)
                    {
                        if (outcomes[k].Success || !outcomes[k].Blocked)
                        {
                            blocked.Remove(group[k]);
                            results[group[k]] = Completed(calls[group[k]], outcomes[k], invocations, failures);
                        }
                    }
                }

                foreach (var (i, result) in blocked)
                {
                    // What a waiting proposal frees (e.g. the gym moved away) can only follow it, so it
                    // waits for the same "yes" instead of failing.
                    if (await JoinProposalsAsync(calls[i], proposals, ct) is { } joined)
                    {
                        failures.Track(calls[i], true, "");
                        results[i] = joined;
                        continue;
                    }

                    blockedNow.Add(calls[i]);
                    results[i] = Completed(calls[i], result, invocations, failures);
                }

                session.Add(new ChatMessage(ChatRole.Tool, ToolResults: results.Select(r => r!).ToList()));
            }

            await SettleAsync(proposals, deferred, blockedNow, failures, ct);
        }
        catch (Exception ex)
        {
            session.RollbackTo(checkpoint);
            // What was already done stays done, so it must be logged and reported.
            var partial = await CommitAsync(recording, performed, CancellationToken.None);
            if (partial is null)
                throw;

            session.Notes.Add($"Перед збоєм уже виконано: {string.Join("; ", performed)}.");
            if (ex is LLMException)
                throw new LLMException(ex.Message, ex) { ChangeId = partial, Performed = performed };
            throw;
        }

        if (answer is null)
        {
            answer = "Не вдалося завершити запит: перевищено ліміт кроків.";
            session.Add(new ChatMessage(ChatRole.Assistant, answer));
        }

        // While nothing has changed yet, the model's account of a proposal is unreliable (it has
        // claimed both success and failure), so only the program's own text is shown.
        if (proposals.Count > 0 && performed.Count == 0)
            answer = "";

        // Whatever the model wrote, the program itself says what did not work.
        if (failures.Notice() is { } notice)
            answer = $"{answer}\n\n{notice}".Trim();

        var proposalId = session.Propose(proposals);
        if (proposals.Count > 0)
            answer = $"{answer}\n\n{ConfirmationPrompt(proposals)}".Trim();
        else if (memorySwitch.Enabled)
            // A turn with an unconfirmed fact must not reach memory through the episode log either.
            await memory.StoreEpisodeAsync(new Episode(clock.GetLocalNow(), request.Text, answer), ct);

        // The episode is part of the change, so undoing also forgets what was said about it.
        var changeId = await CommitAsync(recording, performed, ct);
        timer.Stop();

        return new AssistantResponse(answer, invocations, usage, timer.Elapsed - retryDelay, retryDelay, modelCalls)
        {
            ChangeId = changeId,
            ProposalId = proposalId
        };
    }

    /// <summary>Answers a proposal without typing, e.g. from a button.</summary>
    /// <returns>Null when that proposal is no longer waiting.</returns>
    public async Task<AssistantResponse?> AnswerProposalAsync(string proposalId, bool confirmed, CancellationToken ct = default)
    {
        if (session.PendingId != proposalId)
            return null;

        var request = new UserRequest(confirmed ? "так" : "ні", clock.GetLocalNow());
        var pending = session.Pending;
        session.Propose([]);
        return await ResolvePendingAsync(request, pending, confirmed, Stopwatch.StartNew(), ct);
    }

    /// <summary>
    /// An action the user picked from buttons, without the model. The autonomy settings apply
    /// as they do to the model's own calls.
    /// </summary>
    public async Task<AssistantResponse> PerformChosenAsync(
        string toolName, JsonObject arguments, CancellationToken ct = default)
    {
        var timer = Stopwatch.StartNew();
        session.Propose([]);

        AssistantResponse Answer(string text, List<ToolInvocation>? invocations = null) =>
            new(text, invocations ?? [], TokenUsage.Zero, timer.Elapsed, TimeSpan.Zero, 0);

        AutonomyMode? mode = router.ActionKindOf(toolName) is { } kind ? await autonomy.GetAsync(kind, ct) : null;
        if (mode == AutonomyMode.Off)
            return Answer($"{Forbidden} Нічого не змінено.");

        var description = await router.DescribeAsync(toolName, arguments, [], ct);
        if (!description.Success)
            return Answer($"Не вдалося: {description.Content}");

        if (mode == AutonomyMode.Ask)
        {
            PendingAction[] proposal = [new PendingAction(toolName, arguments, description.Content)];
            return Answer(ConfirmationPrompt(proposal)) with { ProposalId = session.Propose(proposal) };
        }

        var performed = new List<string>();
        var recording = changes.Begin();
        var result = await PerformAsync(toolName, arguments, performed, ct);
        var changeId = await CommitAsync(recording, performed, ct);
        var text = result.Success ? $"Виконано: {description.Content}" : $"Не вдалося: {result.Content}";
        session.Notes.Add($"Користувач обрав дію кнопкою. {text}");
        return Answer(text, [Invocation(toolName, arguments, result)]) with { ChangeId = changeId };
    }

    /// <summary>Undoes the changes of one answer and tells the model about it.</summary>
    public async Task<UndoResult> UndoAsync(string changeId, CancellationToken ct = default)
    {
        var result = await changes.UndoAsync(changeId, ct);
        if (result.Success)
        {
            session.ForgetChange(changeId);
            session.Notes.Add($"Користувач скасував зміни, вони більше не діють. {result.Message}");
        }

        return result;
    }

    /// <summary>Logs the changes and counts them as made in this conversation, so they can be undone from it.</summary>
    private async Task<string?> CommitAsync(
        ChangeTrackingStorage.Recording recording, IReadOnlyList<string> performed, CancellationToken ct)
    {
        var id = await changes.CommitAsync(recording, performed, ct);
        session.AddChange(id);
        return id;
    }

    public async Task<UndoResult> UndoLastAsync(CancellationToken ct = default)
    {
        var last = (await changes.GetAllAsync(ct)).LastOrDefault(c => !c.Undone);
        return last is null ? new UndoResult(false, "Немає змін, які можна скасувати.") : await UndoAsync(last.Id, ct);
    }

    /// <summary>Runs a call; a successful change is added to the list of performed actions.</summary>
    /// <param name="rest">Changes of the same set done right after this one (see <see cref="PerformTogetherAsync"/>).</param>
    private async Task<ModuleResult> PerformAsync(
        string toolName, JsonObject arguments, List<string> performed, CancellationToken ct,
        IReadOnlyList<PendingAction>? rest = null)
    {
        var changing = router.ActionKindOf(toolName) is not null;
        // Described before running: afterwards a deleted or moved item no longer looks the same.
        var description = changing ? await router.DescribeAsync(toolName, arguments, rest ?? [], ct) : null;
        var result = rest is null
            ? await router.DispatchAsync(toolName, arguments, moduleContext, ct)
            : await router.DispatchTogetherAsync(toolName, arguments, rest, moduleContext, ct);
        if (changing && result.Success)
            performed.Add(description!.Success ? description.Content : router.LabelOf(toolName));
        return result;
    }

    private static PendingAction AsPending(ToolCall call) => new(call.Name, call.Arguments, "");

    /// <summary>
    /// Whether changes that block one another all fit once the rest of them are done, as if their
    /// items were taken off the calendar and put back one by one (e.g. two events swap places).
    /// </summary>
    /// <param name="others">Other changes assumed done as well, e.g. proposals waiting for the same "yes".</param>
    /// <returns>What each change would do, or null when there is no such set or it does not fit.</returns>
    private async Task<List<string>?> FitTogetherAsync(
        IReadOnlyList<PendingAction> group, IReadOnlyList<PendingAction> others, CancellationToken ct)
    {
        if (group.Count < 2)
            return null;

        var descriptions = new List<string>();
        foreach (var action in group)
        {
            var rest = others.Concat(group.Where(a => !ReferenceEquals(a, action))).ToList();
            var description = await router.DescribeAsync(action.ToolName, action.Arguments, rest, ct);
            if (!description.Success)
                return null;
            descriptions.Add(description.Content);
        }

        return descriptions;
    }

    /// <summary>
    /// Does a set checked by <see cref="FitTogetherAsync"/>: each change is made as if the ones after
    /// it were already done, so no step is refused because of an item that is about to move.
    /// </summary>
    private async Task<ModuleResult[]> PerformTogetherAsync(
        IReadOnlyList<PendingAction> group, List<string> performed, CancellationToken ct)
    {
        var results = new ModuleResult[group.Count];
        for (var i = 0; i < group.Count; i++)
            results[i] = await PerformAsync(group[i].ToolName, group[i].Arguments, performed, ct, [.. group.Skip(i + 1)]);
        return results;
    }

    /// <summary>
    /// Every proposal is checked before the user sees it. One that cannot be done now waits in
    /// <paramref name="deferred"/>: another change of the same request may still make it possible.
    /// </summary>
    private async Task<ToolResult> ProposeAsync(
        ToolCall call, List<PendingAction> proposals, List<ToolCall> deferred, CancellationToken ct)
    {
        // A newer call about the same thing replaces the one still waiting.
        deferred.RemoveAll(d => ToolFailures.SameSubject(d, call));

        var description = await router.DescribeAsync(call.Name, call.Arguments, proposals, ct);
        if (!description.Success)
        {
            deferred.Add(call);
            if (!description.Blocked)
                return new ToolResult(call.Id, call.Name, false, description.Content);

            return new ToolResult(call.Id, call.Name, true,
                $"Ще не виконано і зараз неможливо: {description.Content} Якщо інша зміна в цьому ж запиті усуне " +
                "причину (наприклад, перенесення події, що займає цей час), дію запропонують користувачу разом із нею; " +
                "інакше програма сама запропонує найближчий можливий варіант. Не викликай інструмент повторно з тими самими параметрами.");
        }

        if (!proposals.Any(p => p.Description == description.Content))
            proposals.Add(new PendingAction(call.Name, call.Arguments, description.Content));

        return new ToolResult(call.Id, call.Name, true,
            $"Ще не виконано: {description.Content}. Це не помилка: користувачу покажуть це й попросять підтвердити. " +
            "Не викликай інструмент повторно і не стверджуй, що це зроблено.");
    }

    /// <summary>
    /// Once the whole request is known: waiting changes are checked again with all other proposals
    /// done, so the order of the model's calls does not matter. A change that still cannot be done
    /// is replaced by the closest one that can, which the user has to confirm.
    /// </summary>
    private async Task SettleAsync(
        List<PendingAction> proposals, List<ToolCall> deferred, List<ToolCall> blockedNow, ToolFailures failures,
        CancellationToken ct)
    {
        // Blocked changes the model has not done another way since (that clears the failure).
        var stillBlocked = blockedNow.Where(failures.Calls.Contains).ToList();
        for (var progress = deferred.Count > 0 || stillBlocked.Count > 0; progress;)
        {
            progress = false;
            foreach (var call in deferred.ToList())
            {
                var description = await router.DescribeAsync(call.Name, call.Arguments, proposals, ct);
                if (!description.Success)
                    continue;

                deferred.Remove(call);
                failures.Track(call, true, "");
                progress = true;
                if (!proposals.Any(p => p.Description == description.Content))
                    proposals.Add(new PendingAction(call.Name, call.Arguments, description.Content));
            }

            foreach (var call in stillBlocked.ToList())
            {
                if (await JoinProposalsAsync(call, proposals, ct) is null)
                    continue;

                stillBlocked.Remove(call);
                failures.Track(call, true, "");
                progress = true;
            }
        }

        // What is left may only fit as a whole, e.g. two events that swap places.
        List<ToolCall> group = [.. deferred, .. stillBlocked];
        if (await FitTogetherAsync([.. group.Select(AsPending)], proposals, ct) is { } descriptions)
        {
            for (var k = 0; k < group.Count; k++)
            {
                deferred.Remove(group[k]);
                failures.Track(group[k], true, "");
                if (!proposals.Any(p => p.Description == descriptions[k]))
                    proposals.Add(new PendingAction(group[k].Name, group[k].Arguments, descriptions[k]));
            }
        }

        // Changes the model asked to do at once that failed stay failed, but may also get an alternative.
        var unresolved = deferred.Concat(failures.Calls.Where(c => !deferred.Contains(c))).ToList();
        foreach (var call in unresolved)
        {
            if (router.ActionKindOf(call.Name) is not { } kind || await autonomy.GetAsync(kind, ct) == AutonomyMode.Off)
                continue;

            if (await router.SuggestAlternativeAsync(call.Name, call.Arguments, proposals, moduleContext, ct) is { } alternative)
            {
                proposals.Add(alternative);
                // The model may have claimed a change it did at once succeeded, so that failure stays reported.
                if (deferred.Contains(call))
                    failures.Forget(call);
            }
            else if (deferred.Contains(call))
            {
                var description = await router.DescribeAsync(call.Name, call.Arguments, proposals, ct);
                failures.Track(call, false, description.Content);
            }
        }
    }

    /// <summary>
    /// A change that could not be done at once but becomes possible once the waiting proposals are
    /// done is added to them. Null when there are none or they do not help.
    /// </summary>
    private async Task<ToolResult?> JoinProposalsAsync(ToolCall call, List<PendingAction> proposals, CancellationToken ct)
    {
        if (proposals.Count == 0)
            return null;

        var description = await router.DescribeAsync(call.Name, call.Arguments, proposals, ct);
        if (!description.Success)
            return null;

        if (!proposals.Any(p => p.Description == description.Content))
            proposals.Add(new PendingAction(call.Name, call.Arguments, description.Content));

        return new ToolResult(call.Id, call.Name, true,
            $"Ще не виконано: {description.Content}. Цей час звільнить інша запропонована зміна, тому користувачу " +
            "покажуть обидві й попросять підтвердити. Не викликай інструмент повторно і не стверджуй, що це зроблено.");
    }

    /// <summary>Logs a finished call and turns it into the result the model sees.</summary>
    private ToolResult Completed(ToolCall call, ModuleResult result, List<ToolInvocation> invocations, ToolFailures failures)
    {
        invocations.Add(Invocation(call.Name, call.Arguments, result));
        failures.Track(call, result.Success, result.Content);
        var toolResult = new ToolResult(call.Id, call.Name, result.Success, result.Content);
        return result.Success ? toolResult : Failed(toolResult);
    }

    /// <summary>The result the model sees when a call failed.</summary>
    private static ToolResult Failed(ToolResult result) => result with
    {
        Content = $"ПОМИЛКА: {result.Content} Дію не виконано і даних не отримано. " +
            "Не вгадуй результат: прямо скажи користувачу, що це не вдалося."
    };

    /// <summary>Executes or drops the proposed calls without asking the model.</summary>
    private async Task<AssistantResponse> ResolvePendingAsync(
        UserRequest request, IReadOnlyList<PendingAction> pending, bool confirmed, Stopwatch timer, CancellationToken ct)
    {
        var invocations = new List<ToolInvocation>();
        var lines = new List<string>();
        string? changeId = null;
        if (confirmed)
        {
            var performed = new List<string>();
            var recording = changes.Begin();
            // The proposal was checked as a whole, so a change blocked by another one (e.g. a time
            // the other frees) runs after it, whatever the order.
            var outcomes = new ModuleResult?[pending.Count];
            for (var progress = true; progress;)
            {
                progress = false;
                for (var i = 0; i < pending.Count; i++)
                {
                    if (outcomes[i] is { } done && (done.Success || !done.Blocked))
                        continue;

                    outcomes[i] = await PerformAsync(pending[i].ToolName, pending[i].Arguments, performed, ct);
                    progress |= outcomes[i]!.Success;
                }
            }

            // Changes that block each other, e.g. two events swapping places.
            var group = Enumerable.Range(0, pending.Count).Where(i => outcomes[i] is { Success: false, Blocked: true }).ToList();
            if (await FitTogetherAsync([.. group.Select(i => pending[i])], [], ct) is not null)
            {
                var together = await PerformTogetherAsync([.. group.Select(i => pending[i])], performed, ct);
                for (var k = 0; k < group.Count; k++)
                    outcomes[group[k]] = together[k];
            }

            for (var i = 0; i < pending.Count; i++)
            {
                var (action, result) = (pending[i], outcomes[i]!);
                invocations.Add(Invocation(action.ToolName, action.Arguments, result));
                lines.Add(result.Success ? $"Виконано: {action.Description}" : $"Не вдалося ({action.Description}): {result.Content}");
            }

            changeId = await CommitAsync(recording, performed, ct);
        }
        else
        {
            lines.Add("Гаразд, нічого не змінюю.");
        }

        var answer = string.Join('\n', lines);
        session.Add(new ChatMessage(ChatRole.User, request.Text));
        session.Add(new ChatMessage(ChatRole.Assistant, answer));
        return new AssistantResponse(answer, invocations, TokenUsage.Zero, timer.Elapsed, TimeSpan.Zero, 0)
        {
            ChangeId = changeId
        };
    }

    private ToolInvocation Invocation(string toolName, JsonObject arguments, ModuleResult result) =>
        new(router.FindModuleId(toolName) ?? "?", toolName, arguments.ToJsonString(LogJson), result.Success, result.Content);

    private static string ConfirmationPrompt(IEnumerable<PendingAction> proposals) =>
        $"Потрібне підтвердження:\n{string.Join('\n', proposals.Select(p => $"• {p.Description}"))}\nПідтвердити?";
}
