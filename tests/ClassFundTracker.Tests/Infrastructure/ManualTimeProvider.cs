namespace ClassFundTracker.Tests.Infrastructure;

// A clock the test moves by hand, for code that accepts a TimeProvider (VerificationEmailThrottle).
// Avoids real waiting and makes time-window tests exact.
public sealed class ManualTimeProvider : TimeProvider
{
    private DateTimeOffset _now;

    public ManualTimeProvider(DateTimeOffset start) => _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now = _now.Add(by);
}
