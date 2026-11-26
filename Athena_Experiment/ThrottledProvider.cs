using System.Diagnostics;
using Athena_Core.Core;

namespace Athena_Experiment;

/// <summary>
/// Keeps a minimum interval between model calls so the free tier limits are not hit.
/// The waiting is reported as retry delay and therefore excluded from latency.
/// </summary>
public sealed class ThrottledProvider(ILLMProvider inner, TimeSpan minInterval) : ILLMProvider
{
    private long? _lastCall;

    public string ProviderId => inner.ProviderId;

    public string ModelName => inner.ModelName;

    public async Task<LLMResponse> SendAsync(
        string systemPrompt, IReadOnlyList<ChatMessage> history, IReadOnlyList<ToolDefinition> tools,
        LLMSettings settings, CancellationToken ct = default)
    {
        var waited = TimeSpan.Zero;
        if (_lastCall is { } last && minInterval - Stopwatch.GetElapsedTime(last) is var pause && pause > TimeSpan.Zero)
        {
            await Task.Delay(pause, ct);
            waited = pause;
        }

        try
        {
            var response = await inner.SendAsync(systemPrompt, history, tools, settings, ct);
            return response with { RetryDelay = response.RetryDelay + waited };
        }
        finally
        {
            _lastCall = Stopwatch.GetTimestamp();
        }
    }
}
