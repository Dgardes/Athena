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
                session.Add(response.Message);

                var calls = response.Message.ToolCalls;
                if (calls is null || calls.Count == 0)
                {
                    answer = response.Message.Text ?? "";
                    break;
                }

                var results = new List<ToolResult>();
                foreach (var call in calls)
                {
                    AutonomyMode? mode = router.ActionKindOf(call.Name) is { } kind ? await autonomy.GetAsync(kind, ct) : null;
                    if (mode == AutonomyMode.Off)
                    {
                        failures.Track(call, false, Forbidden);
                        results.Add(Failed(new ToolResult(call.Id, call.Name, false, Forbidden)));
                        continue;
                    }

                    if (mode == AutonomyMode.Ask)
                    {
                        var proposed = await ProposeAsync(call, proposals, ct);
                        failures.Track(call, proposed.Success, proposed.Content);
                        results.Add(proposed.Success ? proposed : Failed(proposed));
                        continue;
                    }

                    var result = await PerformAsync(call.Name, call.Arguments, performed, ct);
                    var toolResult = new ToolResult(call.Id, call.Name, result.Success, result.Content);
                    results.Add(result.Success ? toolResult : Failed(toolResult));
                    invocations.Add(Invocation(call.Name, call.Arguments, result));
                    failures.Track(call, result.Success, result.Content);
                }

                session.Add(new ChatMessage(ChatRole.Tool, ToolResults: results));
            }
        }
        catch (Exception ex)
        {
            session.RollbackTo(checkpoint);
            // What was already done stays done, so it must be logged and reported.
            var partial = await changes.CommitAsync(recording, performed, CancellationToken.None);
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
        var changeId = await changes.CommitAsync(recording, performed, ct);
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
        var changeId = await changes.CommitAsync(recording, performed, ct);
        var text = result.Success ? $"Виконано: {description.Content}" : $"Не вдалося: {result.Content}";
        session.Notes.Add($"Користувач обрав дію кнопкою. {text}");
        return Answer(text, [Invocation(toolName, arguments, result)]) with { ChangeId = changeId };
    }

    /// <summary>Undoes the changes of one answer and tells the model about it.</summary>
    public async Task<UndoResult> UndoAsync(string changeId, CancellationToken ct = default)
    {
        var result = await changes.UndoAsync(changeId, ct);
        if (result.Success)
            session.Notes.Add($"Користувач скасував зміни, вони більше не діють. {result.Message}");
        return result;
    }

    public async Task<UndoResult> UndoLastAsync(CancellationToken ct = default)
    {
        var last = (await changes.GetAllAsync(ct)).LastOrDefault(c => !c.Undone);
        return last is null ? new UndoResult(false, "Немає змін, які можна скасувати.") : await UndoAsync(last.Id, ct);
    }

    /// <summary>Runs a call; a successful change is added to the list of performed actions.</summary>
    private async Task<ModuleResult> PerformAsync(
        string toolName, JsonObject arguments, List<string> performed, CancellationToken ct)
    {
        var changing = router.ActionKindOf(toolName) is not null;
        // Described before running: afterwards a deleted or moved item no longer looks the same.
        var description = changing ? await router.DescribeAsync(toolName, arguments, [], ct) : null;
        var result = await router.DispatchAsync(toolName, arguments, moduleContext, ct);
        if (changing && result.Success)
            performed.Add(description!.Success ? description.Content : router.LabelOf(toolName));
        return result;
    }

    private async Task<ToolResult> ProposeAsync(ToolCall call, List<PendingAction> proposals, CancellationToken ct)
    {
        var description = await router.DescribeAsync(call.Name, call.Arguments, proposals, ct);
        if (!description.Success)
            return new ToolResult(call.Id, call.Name, false, description.Content);

        if (!proposals.Any(p => p.Description == description.Content))
            proposals.Add(new PendingAction(call.Name, call.Arguments, description.Content));

        return new ToolResult(call.Id, call.Name, true,
            $"Ще не виконано: {description.Content}. Це не помилка: користувачу покажуть це й попросять підтвердити. " +
            "Не викликай інструмент повторно і не стверджуй, що це зроблено.");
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
            foreach (var action in pending)
            {
                var result = await PerformAsync(action.ToolName, action.Arguments, performed, ct);
                invocations.Add(Invocation(action.ToolName, action.Arguments, result));
                lines.Add(result.Success ? $"Виконано: {action.Description}" : $"Не вдалося ({action.Description}): {result.Content}");
            }

            changeId = await changes.CommitAsync(recording, performed, ct);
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
