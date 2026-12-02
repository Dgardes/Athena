using System.Text.Json.Nodes;
using Athena_Core.Composition;
using Athena_Core.Core;
using Athena_Core.Modules;
using Athena_Core.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Athena_Tests;

/// <summary>Model replaced by a script: each step returns the next prepared message.</summary>
internal sealed class FakeLlmProvider : ILLMProvider
{
    private readonly Queue<Func<IReadOnlyList<ChatMessage>, ChatMessage>> _steps = new();

    public string ProviderId => "fake";

    public string ModelName => "fake-model";

    /// <summary>Called while a request is "at the model".</summary>
    public Action? OnRequest { get; set; }

    public List<(string SystemPrompt, List<ChatMessage> History, List<string> Tools)> Requests { get; } = [];

    public FakeLlmProvider Reply(string text)
    {
        _steps.Enqueue(_ => new ChatMessage(ChatRole.Assistant, text));
        return this;
    }

    public FakeLlmProvider Call(string tool, string arguments)
    {
        _steps.Enqueue(_ => new ChatMessage(ChatRole.Assistant,
            ToolCalls: [new ToolCall($"call-{Requests.Count}", tool, (JsonObject)JsonNode.Parse(arguments)!)]));
        return this;
    }

    /// <summary>Several calls in one answer, as models often send them.</summary>
    public FakeLlmProvider Calls(params (string Tool, string Arguments)[] calls)
    {
        _steps.Enqueue(_ => new ChatMessage(ChatRole.Assistant,
            ToolCalls: calls.Select((c, i) => new ToolCall($"call-{Requests.Count}-{i}", c.Tool, (JsonObject)JsonNode.Parse(c.Arguments)!)).ToList()));
        return this;
    }

    public FakeLlmProvider Fail()
    {
        _steps.Enqueue(_ => throw new LLMException("fake failure"));
        return this;
    }

    public Task<LLMResponse> SendAsync(
        string systemPrompt, IReadOnlyList<ChatMessage> history, IReadOnlyList<ToolDefinition> tools,
        LLMSettings settings, CancellationToken ct = default)
    {
        Requests.Add((systemPrompt, history.ToList(), tools.Select(t => t.Name).ToList()));
        OnRequest?.Invoke();
        return Task.FromResult(new LLMResponse(_steps.Dequeue()(history), new TokenUsage(10, 5, 15)));
    }
}

internal sealed class RecordingNotifications : INotificationService
{
    public List<string> Messages { get; } = [];

    public Task NotifyAsync(string message, CancellationToken ct = default)
    {
        Messages.Add(message);
        return Task.CompletedTask;
    }
}

/// <summary>The real composition with an in-memory database, seed data and a fixed clock.</summary>
internal sealed class TestHost : IAsyncDisposable
{
    public static readonly DateTime Now = new(2026, 11, 26, 9, 0, 0);

    private readonly ServiceProvider _services;

    private TestHost(ServiceProvider services, FakeLlmProvider llm, RecordingNotifications notifications)
    {
        _services = services;
        Llm = llm;
        Notifications = notifications;
    }

    public FakeLlmProvider Llm { get; }

    public RecordingNotifications Notifications { get; }

    public T Get<T>() where T : notnull => _services.GetRequiredService<T>();

    public static async Task<TestHost> CreateAsync(
        bool withMemory = true, DateTime? now = null, Action<IServiceCollection>? configure = null)
    {
        var llm = new FakeLlmProvider();
        var notifications = new RecordingNotifications();
        var collection = new ServiceCollection()
            .AddSingleton<TimeProvider>(new ReferenceClock(now ?? Now))
            .AddSingleton<ILLMProvider>(llm)
            .AddSingleton<INotificationService>(notifications)
            .AddAthena(SqliteStorageProvider.InMemory, withMemory);
        configure?.Invoke(collection);
        var services = collection.BuildServiceProvider();

        await services.GetRequiredService<SeedData>().EnsureSeededAsync();
        return new TestHost(services, llm, notifications);
    }

    public Task<AssistantResponse> AskAsync(string text) =>
        Get<AthenaAgent>().HandleAsync(new UserRequest(text, Get<TimeProvider>().GetLocalNow()));

    public Task<ModuleResult> ExecuteAsync(string moduleId, string tool, string arguments) =>
        Get<IModuleContext>().CallModuleAsync(moduleId, tool, (JsonObject)JsonNode.Parse(arguments)!);

    public ValueTask DisposeAsync() => _services.DisposeAsync();
}
