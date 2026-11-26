namespace Athena_Experiment;

public sealed record SuccessCriteria(
    string Type,
    string? Person = null,
    string? TitleContains = null,
    DateOnly? From = null,
    DateOnly? To = null,
    bool RequireReminder = false,
    string[]? Any = null);

public sealed record Scenario(string Id, string Category, string Request, SuccessCriteria Success);

public sealed record ScenarioSet(DateTime ReferenceDate, List<Scenario> Scenarios);

/// <summary>Result of one scenario in one configuration.</summary>
public sealed record RunResult(
    string ScenarioId,
    string Configuration,
    string Model,
    DateTimeOffset RunAt,
    string Response,
    int ClarifyingQuestions,
    bool ActionDone,
    long TimeMs,
    long RetryWaitMs,
    int InputTokens,
    int OutputTokens,
    int TotalTokens,
    int ModelCalls,
    List<string> ToolCalls,
    List<string> CreatedEvents,
    List<string> CreatedReminders);
