namespace Athena_Core.Providers;

public sealed record ProviderOptions(string Model, string ApiKey)
{
    public int MaxRetries { get; init; } = 5;

    /// <summary>First retry delay; doubles on every next attempt.</summary>
    public TimeSpan RetryBaseDelay { get; init; } = TimeSpan.FromSeconds(2);
}
