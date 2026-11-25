using System.Diagnostics;
using System.Text.Json;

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
    LLMSettings settings,
    TimeProvider clock)
{
    public const int MaxModelCalls = 6;

    private static readonly JsonSerializerOptions LogJson = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<AssistantResponse> HandleAsync(UserRequest request, CancellationToken ct = default)
    {
        var timer = Stopwatch.StartNew();
        var invocations = new List<ToolInvocation>();
        var usage = TokenUsage.Zero;
        var retryDelay = TimeSpan.Zero;
        var modelCalls = 0;
        string? answer = null;

        var systemPrompt = await injector.BuildSystemPromptAsync(request.Text, ct);
        session.Trim();
        var checkpoint = session.History.Count;
        session.Add(new ChatMessage(ChatRole.User, request.Text));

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
                    var result = await router.DispatchAsync(call.Name, call.Arguments, moduleContext, ct);
                    results.Add(new ToolResult(call.Id, call.Name, result.Success, result.Content));
                    invocations.Add(new ToolInvocation(
                        router.FindModuleId(call.Name) ?? "?", call.Name,
                        call.Arguments.ToJsonString(LogJson), result.Success, result.Content));
                }

                session.Add(new ChatMessage(ChatRole.Tool, ToolResults: results));
            }
        }
        catch
        {
            session.RollbackTo(checkpoint);
            throw;
        }

        if (answer is null)
        {
            answer = "Не вдалося завершити запит: перевищено ліміт кроків.";
            session.Add(new ChatMessage(ChatRole.Assistant, answer));
        }

        await memory.StoreEpisodeAsync(new Episode(clock.GetLocalNow(), request.Text, answer), ct);
        timer.Stop();

        return new AssistantResponse(answer, invocations, usage, timer.Elapsed - retryDelay, retryDelay, modelCalls);
    }
}
