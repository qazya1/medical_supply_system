namespace MedicationSystem.Server.Scheduling;

public class ConfiguredTimeProvider(TimeZoneInfo timeZone) : TimeProvider
{
    public override TimeZoneInfo LocalTimeZone { get; } = timeZone;
    public override DateTimeOffset GetUtcNow() => TimeProvider.System.GetUtcNow();
    public override long GetTimestamp() => TimeProvider.System.GetTimestamp();
    public override long TimestampFrequency => TimeProvider.System.TimestampFrequency;
}

public sealed class DemoTimeProvider(TimeZoneInfo timeZone) : ConfiguredTimeProvider(timeZone)
{
    private readonly object _gate = new();
    private TimeSpan _offset;
    public override DateTimeOffset GetUtcNow() { lock (_gate) return TimeProvider.System.GetUtcNow() + _offset; }
    public void Advance(TimeSpan amount) { if (amount <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(amount)); lock (_gate) _offset += amount; }
    public void Reset() { lock (_gate) _offset = TimeSpan.Zero; }
}
