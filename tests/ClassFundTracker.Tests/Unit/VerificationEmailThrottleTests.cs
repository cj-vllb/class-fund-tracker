using ClassFundTracker.Services;
using ClassFundTracker.Tests.Infrastructure;
using Microsoft.Extensions.Caching.Memory;

namespace ClassFundTracker.Tests.Unit;

// TC05 Email Verification Throttling.
// VerificationEmailThrottle limits verification emails:
//   per address  one email every 60 seconds and at most 5 per 24 hours
//   per IP       at most 10 requests per hour
// Each step uses a fresh throttle (own cache and clock), so steps never affect each other. A ManualTimeProvider
// moves time forward instantly; nothing waits in real time. The limits are written as literal numbers so a
// change to them is noticed.
[TestFixture]
public class VerificationEmailThrottleTests
{
    private const string Email = "STUDENT@EXAMPLE.TEST";
    private const string Ip = "203.0.113.5";

    private readonly List<MemoryCache> _caches = new();

    [TearDown]
    public void TearDown()
    {
        _caches.ForEach(c => c.Dispose());
        _caches.Clear();
    }

    private (VerificationEmailThrottle Throttle, ManualTimeProvider Clock) Fresh()
    {
        var cache = new MemoryCache(new MemoryCacheOptions());
        _caches.Add(cache);
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));
        return (new VerificationEmailThrottle(cache, clock), clock);
    }

    [Test]
    public void TC05_EmailVerificationThrottling()
    {
        // ---------- Step 1: 60-second cooldown per address; a refused attempt does not restart it ----------
        // Step 1 - Arrange
        var (cooldownThrottle, cooldownClock) = Fresh();

        // Step 1 - Act
        bool atZero = cooldownThrottle.TryAcquireForEmail(Email);
        cooldownClock.Advance(TimeSpan.FromSeconds(30));
        bool at30 = cooldownThrottle.TryAcquireForEmail(Email);
        cooldownClock.Advance(TimeSpan.FromSeconds(29));
        bool at59 = cooldownThrottle.TryAcquireForEmail(Email);
        cooldownClock.Advance(TimeSpan.FromSeconds(1));
        bool at60 = cooldownThrottle.TryAcquireForEmail(Email);

        // Step 1 - Assert
        Assert.Multiple(() =>
        {
            Assert.That(atZero, Is.True, "Step 1: first email is allowed");
            Assert.That(at30, Is.False, "Step 1: refused 30 s later");
            Assert.That(at59, Is.False, "Step 1: refused 59 s after the first");
            Assert.That(at60, Is.True, "Step 1: allowed 60 s after the first email (refused attempts did not restart the cooldown)");
        });

        // ---------- Step 2: at most 5 emails per address per 24 hours, counted from the oldest ----------
        // Step 2 - Arrange
        var (dailyThrottle, dailyClock) = Fresh();

        // Step 2 - Act
        var firstFive = new List<bool>();
        for (var i = 0; i < 5; i++)
        {
            firstFive.Add(dailyThrottle.TryAcquireForEmail(Email));
            dailyClock.Advance(TimeSpan.FromMinutes(1));
        }
        bool sixth = dailyThrottle.TryAcquireForEmail(Email);
        dailyClock.Advance(TimeSpan.FromDays(1) - TimeSpan.FromMinutes(5));
        bool after24Hours = dailyThrottle.TryAcquireForEmail(Email);

        // Step 2 - Assert
        Assert.Multiple(() =>
        {
            for (var i = 0; i < firstFive.Count; i++)
            {
                Assert.That(firstFive[i], Is.True, $"Step 2: email {i + 1} of 5 is allowed");
            }
            Assert.That(sixth, Is.False, "Step 2: the 6th email within 24 h is refused");
            Assert.That(after24Hours, Is.True, "Step 2: allowed again 24 h after the oldest email");
        });

        // ---------- Step 3: different addresses have separate limits ----------
        // Step 3 - Arrange
        var (addressThrottle, _) = Fresh();
        addressThrottle.TryAcquireForEmail(Email);

        // Step 3 - Act
        bool otherAddress = addressThrottle.TryAcquireForEmail("OTHER@EXAMPLE.TEST");

        // Step 3 - Assert
        Assert.That(otherAddress, Is.True, "Step 3: another address is not limited");

        // ---------- Step 4: at most 10 requests per IP per hour, no cooldown between them; reset after an hour ----------
        // Step 4 - Arrange
        var (ipThrottle, ipClock) = Fresh();

        // Step 4 - Act
        var firstTen = Enumerable.Range(0, 10).Select(_ => ipThrottle.TryAcquireForIp(Ip)).ToList();
        bool eleventh = ipThrottle.TryAcquireForIp(Ip);
        bool otherIp = ipThrottle.TryAcquireForIp("198.51.100.7");
        bool emailAfterIpLimit = ipThrottle.TryAcquireForEmail(Email);
        ipClock.Advance(TimeSpan.FromHours(1));
        bool afterOneHour = ipThrottle.TryAcquireForIp(Ip);

        // Step 4 - Assert
        Assert.Multiple(() =>
        {
            for (var i = 0; i < firstTen.Count; i++)
            {
                Assert.That(firstTen[i], Is.True, $"Step 4: IP request {i + 1} of 10 is allowed");
            }
            Assert.That(eleventh, Is.False, "Step 4: the 11th IP request within an hour is refused");
            Assert.That(otherIp, Is.True, "Step 4: another IP is not limited");
            Assert.That(emailAfterIpLimit, Is.True, "Step 4: the IP limit does not consume the email limit");
            Assert.That(afterOneHour, Is.True, "Step 4: allowed again after one hour");
        });

        // ---------- Step 5: requests without an IP share one "unknown" bucket ----------
        // Step 5 - Arrange
        var (unknownThrottle, _) = Fresh();
        for (var i = 0; i < 10; i++)
        {
            unknownThrottle.TryAcquireForIp(null);
        }

        // Step 5 - Act
        bool emptyIp = unknownThrottle.TryAcquireForIp("");

        // Step 5 - Assert
        Assert.That(emptyIp, Is.False, "Step 5: missing and empty IPs count against the same limit");
    }
}
