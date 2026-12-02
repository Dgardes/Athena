using System.Text.Json.Nodes;

namespace Athena_Core.Core;

/// <summary>Normalized user input (Input Layer).</summary>
public sealed record UserRequest(string Text, DateTimeOffset ReceivedAt);

public enum ChatRole { User, Assistant, Tool }

public sealed record ToolCall(string Id, string Name, JsonObject Arguments);

public sealed record ToolResult(string CallId, string Name, bool Success, string Content);

/// <param name="ProviderState">
/// Opaque data a provider needs to replay its own turn (e.g. reasoning signatures).
/// Only the provider that produced it reads it.
/// </param>
public sealed record ChatMessage(
    ChatRole Role,
    string? Text = null,
    IReadOnlyList<ToolCall>? ToolCalls = null,
    IReadOnlyList<ToolResult>? ToolResults = null,
    object? ProviderState = null);

/// <param name="Parameters">JSON Schema of the tool arguments.</param>
public sealed record ToolDefinition(string Name, string Description, JsonObject Parameters)
{
    /// <summary>What the tool does, in the user's language; used when the program reports on it itself.</summary>
    public string? Label { get; init; }
}

public sealed record LLMSettings
{
    /// <summary>Null means "use the model default".</summary>
    public double? Temperature { get; init; }

    public int? MaxOutputTokens { get; init; }
}

public sealed record TokenUsage(int Input, int Output, int Total)
{
    public static TokenUsage Zero { get; } = new(0, 0, 0);

    public static TokenUsage operator +(TokenUsage a, TokenUsage b) =>
        new(a.Input + b.Input, a.Output + b.Output, a.Total + b.Total);
}

/// <param name="RetryDelay">Time spent waiting between retries; excluded from latency metrics.</param>
public sealed record LLMResponse(ChatMessage Message, TokenUsage Usage, TimeSpan RetryDelay = default);

public sealed class LLMException(string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>Set when actions had already been performed before the model failed.</summary>
    public string? ChangeId { get; init; }

    public IReadOnlyList<string> Performed { get; init; } = [];
}

/// <summary>Relevant slice of long-term memory, already formatted as text lines.</summary>
public sealed record MemorySnapshot(
    IReadOnlyList<string> People,
    IReadOnlyList<string> Episodes,
    IReadOnlyList<string> UpcomingEvents)
{
    public static MemorySnapshot Empty { get; } = new([], [], []);

    /// <summary>What is known about the user.</summary>
    public IReadOnlyList<string> Profile { get; init; } = [];

    public bool IsEmpty => Profile.Count == 0 && People.Count == 0 && Episodes.Count == 0 && UpcomingEvents.Count == 0;
}

public sealed record Episode(DateTimeOffset Timestamp, string UserText, string AssistantText);

public sealed record ModuleResult(bool Success, string Content)
{
    /// <summary>
    /// Failed only because of the current data, e.g. the time is busy; another change of the same
    /// request may make it possible, so the agent tries it again after the others.
    /// </summary>
    public bool Blocked { get; init; }

    public static ModuleResult Ok(string content) => new(true, content);

    public static ModuleResult Fail(string error) => new(false, error);

    public static ModuleResult FailBlocked(string error) => new(false, error) { Blocked = true };
}

public sealed record CalendarEvent(
    string Id,
    string Title,
    DateTime Start,
    DateTime End,
    IReadOnlyList<string> Participants)
{
    public string? CategoryId { get; init; }

    public string? Description { get; init; }

    public TaskPriority Priority { get; init; }

    public bool Done { get; init; }

    /// <summary>When the event was recorded or its "done" mark last changed.</summary>
    public DateTimeOffset? StatusChangedAt { get; init; }
}

public sealed record Reminder(string Id, string Text, DateTime At, bool Delivered = false, string? EventId = null);

/// <summary>A tool call that waits for the user's confirmation.</summary>
public sealed record PendingAction(string ToolName, JsonObject Arguments, string Description);

public sealed record ToolInvocation(string ModuleId, string ToolName, string Arguments, bool Success, string Result);

public sealed record AssistantResponse(
    string Text,
    IReadOnlyList<ToolInvocation> ToolInvocations,
    TokenUsage Usage,
    TimeSpan Duration,
    TimeSpan RetryDelay,
    int ModelCalls)
{
    /// <summary>Identifier in the change log when this answer changed data; it can be undone.</summary>
    public string? ChangeId { get; init; }

    /// <summary>Set when the answer waits for "yes" or "no".</summary>
    public string? ProposalId { get; init; }
}
