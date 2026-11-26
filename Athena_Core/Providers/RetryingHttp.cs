using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Athena_Core.Core;

namespace Athena_Core.Providers;

/// <summary>JSON POST with exponential backoff for 429 and 5xx; timeouts are retried too.</summary>
internal static partial class RetryingHttp
{
    private static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(65);

    public static async Task<(JsonObject Body, TimeSpan RetryDelay)> PostJsonAsync(
        HttpClient http,
        Func<HttpRequestMessage> createRequest,
        ProviderOptions options,
        CancellationToken ct)
    {
        var waited = TimeSpan.Zero;
        for (var attempt = 0; ; attempt++)
        {
            HttpStatusCode status;
            string text;
            TimeSpan? serverDelay;
            var attemptStarted = Stopwatch.GetTimestamp();
            try
            {
                using var request = createRequest();
                using var response = await http.SendAsync(request, ct);
                status = response.StatusCode;
                text = await response.Content.ReadAsStringAsync(ct);
                serverDelay = response.Headers.RetryAfter?.Delta;
                if (response.IsSuccessStatusCode)
                    return (ParseObject(text), waited);
            }
            catch (HttpRequestException ex)
            {
                throw new LLMException($"Не вдалося з'єднатися з API: {ex.Message}", ex);
            }
            catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
            {
                if (attempt >= options.MaxRetries)
                    throw new LLMException("API не відповів вчасно.", ex);

                // A hung request is not part of the model's response time.
                waited += Stopwatch.GetElapsedTime(attemptStarted);
                continue;
            }

            var retryable = status == HttpStatusCode.TooManyRequests || (int)status >= 500;
            if (!retryable || attempt >= options.MaxRetries)
                throw new LLMException($"Помилка API {(int)status}: {ErrorMessage(text)}");

            var backoff = options.RetryBaseDelay * Math.Pow(2, attempt);
            serverDelay ??= RetryDelayFromBody(text);
            var delay = serverDelay > backoff ? serverDelay.Value : backoff;
            if (delay > MaxDelay)
                delay = MaxDelay;

            await Task.Delay(delay, ct);
            waited += delay;
        }
    }

    private static JsonObject ParseObject(string text)
    {
        try
        {
            return JsonNode.Parse(text) as JsonObject ?? throw new LLMException("API повернув неочікувану відповідь.");
        }
        catch (JsonException ex)
        {
            throw new LLMException("API повернув некоректний JSON.", ex);
        }
    }

    private static string ErrorMessage(string body)
    {
        try
        {
            var message = JsonNode.Parse(body)?["error"]?["message"]?.GetValue<string>();
            if (message is not null)
                return message;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // Not a JSON error body; fall through to the raw text.
        }

        return body.Length > 300 ? body[..300] : body;
    }

    /// <summary>Gemini reports the wait time inside the error body, e.g. "retryDelay": "17s".</summary>
    private static TimeSpan? RetryDelayFromBody(string body)
    {
        var match = RetryDelayPattern().Match(body);
        return match.Success
            ? TimeSpan.FromSeconds(double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) + 1)
            : null;
    }

    [GeneratedRegex("\"retryDelay\"\\s*:\\s*\"([0-9.]+)s\"")]
    private static partial Regex RetryDelayPattern();
}
