using System.Net;
using System.Text.Json.Nodes;
using Athena_Core.Core;
using Athena_Core.Providers;

namespace Athena_Tests;

/// <summary>Wire format of the providers, checked without network access.</summary>
public class ProviderTests
{
    private sealed class StubHandler(params (HttpStatusCode Status, string Body)[] responses) : HttpMessageHandler
    {
        private readonly Queue<(HttpStatusCode Status, string Body)> _responses = new(responses);

        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            var (status, body) = _responses.Dequeue();
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    private const string GeminiToolCall =
        """
        {"candidates":[{"content":{"role":"model","parts":[
          {"functionCall":{"name":"list_reminders","args":{},"id":"abc"},"thoughtSignature":"sig"}]}}],
         "usageMetadata":{"promptTokenCount":10,"candidatesTokenCount":2,"thoughtsTokenCount":3,"totalTokenCount":15}}
        """;

    private static readonly ProviderOptions Options = new("test-model", "test-key") { RetryBaseDelay = TimeSpan.FromMilliseconds(1) };

    private static Task<LLMResponse> Send(ILLMProvider provider) =>
        provider.SendAsync("system", [new ChatMessage(ChatRole.User, "hi")], [], new LLMSettings());

    [Fact]
    public async Task GeminiRetriesAfterRateLimitAndServerError()
    {
        var handler = new StubHandler(
            (HttpStatusCode.TooManyRequests, """{"error":{"message":"slow down"}}"""),
            (HttpStatusCode.ServiceUnavailable, "busy"),
            (HttpStatusCode.OK, GeminiToolCall));

        var response = await Send(new GeminiProvider(new HttpClient(handler), Options));

        Assert.Equal(3, handler.Calls);
        Assert.True(response.RetryDelay > TimeSpan.Zero);
        Assert.Equal(new TokenUsage(10, 5, 15), response.Usage);
        Assert.Equal("list_reminders", Assert.Single(response.Message.ToolCalls!).Name);
    }

    [Fact]
    public async Task ClientErrorIsNotRetried()
    {
        var handler = new StubHandler((HttpStatusCode.BadRequest, """{"error":{"message":"bad request"}}"""));

        var error = await Assert.ThrowsAsync<LLMException>(() => Send(new GeminiProvider(new HttpClient(handler), Options)));

        Assert.Equal(1, handler.Calls);
        Assert.Contains("bad request", error.Message);
    }

    [Fact]
    public void GeminiSendsBackThoughtSignatureAndCallId()
    {
        var turn = GeminiProvider.ParseResponse((JsonObject)JsonNode.Parse(GeminiToolCall)!, TimeSpan.Zero).Message;
        var request = GeminiProvider.BuildRequest("system",
        [
            new ChatMessage(ChatRole.User, "hi"),
            turn,
            new ChatMessage(ChatRole.Tool, ToolResults: [new ToolResult("abc", "list_reminders", true, "[]")])
        ], [], new LLMSettings());

        var contents = request["contents"]!.AsArray();
        Assert.Equal("sig", contents[1]!["parts"]![0]!["thoughtSignature"]!.GetValue<string>());
        Assert.Equal("abc", contents[2]!["parts"]![0]!["functionResponse"]!["id"]!.GetValue<string>());
    }

    [Fact]
    public void ClaudeKeepsThinkingOnlyInsideTheCurrentTurn()
    {
        var body = (JsonObject)JsonNode.Parse(
            """
            {"stop_reason":"tool_use","usage":{"input_tokens":7,"output_tokens":3},"content":[
              {"type":"thinking","thinking":"","signature":"s"},
              {"type":"tool_use","id":"t1","name":"list_reminders","input":{}}]}
            """)!;
        var turn = ClaudeProvider.ParseResponse(body, TimeSpan.Zero).Message;
        var result = new ChatMessage(ChatRole.Tool, ToolResults: [new ToolResult("t1", "list_reminders", true, "[]")]);
        var user = new ChatMessage(ChatRole.User, "hi");

        var current = ClaudeProvider.BuildRequest("m", "s", [user, turn, result], [], new LLMSettings());
        var later = ClaudeProvider.BuildRequest("m", "s", [user, turn, result, user], [], new LLMSettings());

        Assert.Equal(2, current["messages"]![1]!["content"]!.AsArray().Count);
        Assert.Single(later["messages"]![1]!["content"]!.AsArray());
        Assert.Equal("t1", current["messages"]![2]!["content"]![0]!["tool_use_id"]!.GetValue<string>());
    }
}
