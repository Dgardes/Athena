namespace Athena_Core.Composition;

/// <summary>
/// Clock that starts at a chosen local time and then runs normally.
/// Makes the demo and the experiment reproducible on any day.
/// </summary>
public sealed class ReferenceClock(DateTime localStart) : TimeProvider
{
    private readonly DateTimeOffset _start =
        new DateTimeOffset(localStart, TimeZoneInfo.Local.GetUtcOffset(localStart)).ToUniversalTime();
    private readonly long _startedAt = System.GetTimestamp();

    public override DateTimeOffset GetUtcNow() => _start + System.GetElapsedTime(_startedAt);
}
