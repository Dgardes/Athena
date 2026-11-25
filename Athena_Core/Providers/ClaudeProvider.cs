using System.Text;
using System.Text.Json.Nodes;
using Athena_Core.Core;

namespace Athena_Core.Providers;

/// <summary>
/// Anthropic Messages API with tool use. Not verified against the live service:
/// the project has no Anthropic key.
/// </summary>
public sealed class ClaudeProvider(HttpClient http, ProviderOptions options) : ILLMProvider
{
    private const string Url = "https://api.anthropic.com/v1/messages";
    private const string ApiVersion = "2026-10-21";
    private const string FallbackBeta = "server-side-fallback-2026-07-01";
    private const int DefaultMaxTokens = 16000;

    /// <summary>Raw content blocks of a model turn, including thinking blocks.</summary>
    private sealed record ClaudeTurn(JsonArray Content);

    public string ProviderId => "claude";

    public string ModelName => options.Model;

    public async Task<LLMResponse> SendAsync(
        string systemPrompt,
        IReadOnlyList<ChatMessage> history,
        IReadOnlyList<ToolDefinition> tools,
        LLMSettings settings,
        CancellationToken ct = default)
    {
        var payload = BuildRequest(options.Model, systemPrompt, history, tools, settings).ToJsonString();
        var (body, retryDelay) = await RetryingHttp.PostJsonAsync(http, () =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, Url)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
            request.Headers.Add("x-api-key", options.ApiKey);
            request.Headers.Add("anthropic-version", ApiVersion);
            request.Headers.Add("anthropic-beta", FallbackBeta);
            return request;
        }, options, ct);

        return ParseResponse(body, retryDelay);
    }

    internal static JsonObject BuildRequest(
        string model,
        string systemPrompt,
        IReadOnlyList<ChatMessage> history,
        IReadOnlyList<ToolDefinition> tools,
        LLMSettings settings)
    {
        // Thinking blocks are replayed only inside the current turn: the system prompt changes
        // with the memory snapshot, so blocks from earlier turns would no longer match.
        var currentTurnStart = 0;
        for (var i = 0; i < history.Count; i++)
        {
            if (history[i].Role == ChatRole.User)
                currentTurnStart = i;
        }

        var messages = new JsonArray();
        for (var i = 0; i < history.Count; i++)
            messages.Add(ToMessage(history[i], keepThinking: i > currentTurnStart));

        // Sampling parameters are not sent: current models reject them.
        var request = new JsonObject
        {
            ["model"] = model,
            ["max_tokens"] = settings.MaxOutputTokens ?? DefaultMaxTokens,
            ["system"] = systemPrompt,
            ["messages"] = messages,
            ["fallbacks"] = "default"
        };

        if (tools.Count > 0)
        {
            var declarations = new JsonArray();
            foreach (var tool in tools)
            {
                declarations.Add(new JsonObject
                {
                    ["name"] = tool.Name,
                    ["description"] = tool.Description,
                    ["input_schema"] = tool.Parameters.DeepClone()
                });
            }

            request["tools"] = declarations;
        }

        return request;
    }

    private static JsonObject ToMessage(ChatMessage message, bool keepThinking)
    {
        var content = new JsonArray();
        if (message.ProviderState is ClaudeTurn turn)
        {
            foreach (var block in turn.Content)
            {
                var type = block?["type"]?.GetValue<string>();
                if (keepThinking || type is not ("thinking" or "redacted_thinking"))
                    content.Add(block?.DeepClone());
            }
        }
        else if (message.Role == ChatRole.Tool)
        {
            // All results of one turn go into a single user message.
            foreach (var result in message.ToolResults ?? [])
            {
                content.Add(new JsonObject
                {
                    ["type"] = "tool_result",
                    ["tool_use_id"] = result.CallId,
                    ["content"] = result.Content,
                    ["is_error"] = !result.Success
                });
            }
        }
        else
        {
            if (!string.IsNullOrEmpty(message.Text))
                content.Add(new JsonObject { ["type"] = "text", ["text"] = message.Text });
            foreach (var call in message.ToolCalls ?? [])
            {
                content.Add(new JsonObject
                {
                    ["type"] = "tool_use",
                    ["id"] = call.Id,
                    ["name"] = call.Name,
                    ["input"] = call.Arguments.DeepClone()
                });
            }
        }

        return new JsonObject
        {
            ["role"] = message.Role == ChatRole.Assistant ? "assistant" : "user",
            ["content"] = content
        };
    }

    internal static LLMResponse ParseResponse(JsonObject body, TimeSpan retryDelay)
    {
        var stopReason = body["stop_reason"]?.GetValue<string>();
        if (stopReason is "refusal")
            throw new LLMException("Claude відмовився відповідати на цей запит.");

        var content = body["content"]?.AsArray() ?? throw new LLMException("Claude не повернув відповіді.");
        var text = new StringBuilder();
        var calls = new List<ToolCall>();
        foreach (var block in content.OfType<JsonObject>())
        {
            switch (block["type"]?.GetValue<string>())
            {
                case "text":
                    text.Append(block["text"]!.GetValue<string>());
                    break;
                case "tool_use":
                    calls.Add(new ToolCall(
                        block["id"]!.GetValue<string>(),
                        block["name"]!.GetValue<string>(),
                        block["input"] is JsonObject input ? (JsonObject)input.DeepClone() : []));
                    break;
            }
        }

        // A truncated tool call must not be executed.
        if (stopReason is "max_tokens" && calls.Count > 0)
            throw new LLMException("Відповідь Claude обрізано посеред виклику інструмента.");

        var usage = body["usage"];
        var inputTokens = Count(usage, "input_tokens")
            + Count(usage, "cache_creation_input_tokens")
            + Count(usage, "cache_read_input_tokens");
        var output = Count(usage, "output_tokens");

        var message = new ChatMessage(
            ChatRole.Assistant,
            text.Length > 0 ? text.ToString().Trim() : null,
            calls,
            ProviderState: new ClaudeTurn((JsonArray)content.DeepClone()));

        return new LLMResponse(message, new TokenUsage(inputTokens, output, inputTokens + output), retryDelay);
    }

    private static int Count(JsonNode? usage, string name) => usage?[name]?.GetValue<int>() ?? 0;
}
