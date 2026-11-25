using System.Text;
using System.Text.Json.Nodes;
using Athena_Core.Core;

namespace Athena_Core.Providers;

/// <summary>Gemini generateContent API with function calling.</summary>
public sealed class GeminiProvider(HttpClient http, ProviderOptions options) : ILLMProvider
{
    private const string BaseUrl = "https://generativelanguage.googleapis.com/v1beta/models/";
    private const string LocalIdPrefix = "local_";

    /// <summary>Raw model parts; they carry thought signatures that must be sent back unchanged.</summary>
    private sealed record GeminiTurn(JsonArray Parts);

    public string ProviderId => "gemini";

    public string ModelName => options.Model;

    public async Task<LLMResponse> SendAsync(
        string systemPrompt,
        IReadOnlyList<ChatMessage> history,
        IReadOnlyList<ToolDefinition> tools,
        LLMSettings settings,
        CancellationToken ct = default)
    {
        var payload = BuildRequest(systemPrompt, history, tools, settings).ToJsonString();
        var (body, retryDelay) = await RetryingHttp.PostJsonAsync(http, () =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}{options.Model}:generateContent")
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
            request.Headers.Add("x-goog-api-key", options.ApiKey);
            return request;
        }, options, ct);

        return ParseResponse(body, retryDelay);
    }

    internal static JsonObject BuildRequest(
        string systemPrompt,
        IReadOnlyList<ChatMessage> history,
        IReadOnlyList<ToolDefinition> tools,
        LLMSettings settings)
    {
        var contents = new JsonArray();
        foreach (var message in history)
            contents.Add(ToContent(message));

        var request = new JsonObject
        {
            ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(TextPart(systemPrompt)) },
            ["contents"] = contents
        };

        if (tools.Count > 0)
        {
            var declarations = new JsonArray();
            foreach (var tool in tools)
            {
                var declaration = new JsonObject { ["name"] = tool.Name, ["description"] = tool.Description };
                // Gemini rejects an object schema without properties.
                if (tool.Parameters["properties"] is JsonObject { Count: > 0 })
                    declaration["parameters"] = tool.Parameters.DeepClone();
                declarations.Add(declaration);
            }

            request["tools"] = new JsonArray(new JsonObject { ["functionDeclarations"] = declarations });
        }

        var config = new JsonObject();
        if (settings.Temperature is { } temperature)
            config["temperature"] = temperature;
        if (settings.MaxOutputTokens is { } maxTokens)
            config["maxOutputTokens"] = maxTokens;
        if (config.Count > 0)
            request["generationConfig"] = config;

        return request;
    }

    private static JsonObject ToContent(ChatMessage message)
    {
        var parts = new JsonArray();
        if (message.ProviderState is GeminiTurn turn)
        {
            parts = (JsonArray)turn.Parts.DeepClone();
        }
        else if (message.Role == ChatRole.Tool)
        {
            foreach (var result in message.ToolResults ?? [])
            {
                var response = new JsonObject
                {
                    ["name"] = result.Name,
                    ["response"] = new JsonObject { [result.Success ? "result" : "error"] = result.Content }
                };
                if (!result.CallId.StartsWith(LocalIdPrefix, StringComparison.Ordinal))
                    response["id"] = result.CallId;
                parts.Add(new JsonObject { ["functionResponse"] = response });
            }
        }
        else
        {
            if (!string.IsNullOrEmpty(message.Text))
                parts.Add(TextPart(message.Text));
            foreach (var call in message.ToolCalls ?? [])
            {
                parts.Add(new JsonObject
                {
                    ["functionCall"] = new JsonObject { ["name"] = call.Name, ["args"] = call.Arguments.DeepClone() }
                });
            }
        }

        return new JsonObject
        {
            ["role"] = message.Role == ChatRole.Assistant ? "model" : "user",
            ["parts"] = parts
        };
    }

    private static JsonObject TextPart(string text) => new() { ["text"] = text };

    internal static LLMResponse ParseResponse(JsonObject body, TimeSpan retryDelay)
    {
        var candidate = body["candidates"]?.AsArray().FirstOrDefault()
            ?? throw new LLMException($"Gemini не повернув відповіді: {body["promptFeedback"]?.ToJsonString() ?? "причина невідома"}");
        var parts = candidate["content"]?["parts"]?.AsArray() ?? [];

        var text = new StringBuilder();
        var calls = new List<ToolCall>();
        foreach (var part in parts.OfType<JsonObject>())
        {
            if (part["functionCall"] is JsonObject call)
            {
                calls.Add(new ToolCall(
                    call["id"]?.GetValue<string>() ?? LocalIdPrefix + Guid.NewGuid().ToString("N"),
                    call["name"]!.GetValue<string>(),
                    call["args"] is JsonObject args ? (JsonObject)args.DeepClone() : []));
            }
            else if (part["thought"]?.GetValue<bool>() != true && part["text"] is { } value)
            {
                text.Append(value.GetValue<string>());
            }
        }

        if (calls.Count == 0 && text.Length == 0)
            throw new LLMException($"Gemini повернув порожню відповідь (finishReason: {candidate["finishReason"]}).");

        var usage = body["usageMetadata"];
        var message = new ChatMessage(
            ChatRole.Assistant,
            text.Length > 0 ? text.ToString().Trim() : null,
            calls,
            ProviderState: new GeminiTurn((JsonArray)parts.DeepClone()));

        return new LLMResponse(
            message,
            new TokenUsage(
                Count(usage, "promptTokenCount"),
                Count(usage, "candidatesTokenCount") + Count(usage, "thoughtsTokenCount"),
                Count(usage, "totalTokenCount")),
            retryDelay);
    }

    private static int Count(JsonNode? usage, string name) => usage?[name]?.GetValue<int>() ?? 0;
}
