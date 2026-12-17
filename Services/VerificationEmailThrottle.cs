using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;

namespace ClassFundTracker.Services;

// Limits how often verification emails can be triggered, so Register / Resend can't be used to flood
// an inbox or to send mail in bulk through Fund-o's SMTP account.
//
//   per address  at most one email every 60 seconds and 5 per 24 hours
//   per IP       at most 10 verification requests per hour (Register sends + Resend attempts)
//
// Counters live in memory: they reset when the app restarts and are per instance (see CLAUDE.md §10 on
// scale-out). Addresses are stored only as a SHA-256 hash.
public sealed class VerificationEmailThrottle
{
    public static readonly TimeSpan EmailCooldown = TimeSpan.FromSeconds(60);
    public const int MaxPerEmailPerDay = 5;
    public const int MaxPerIpPerHour = 10;

    private readonly IMemoryCache _cache;
    private readonly TimeProvider _clock;
    private readonly object _gate = new();

    public VerificationEmailThrottle(IMemoryCache cache, TimeProvider? clock = null)
    {
        _cache = cache;
        _clock = clock ?? TimeProvider.System;
    }

    // Counts one request from this IP. False when the hourly limit is reached.
    public bool TryAcquireForIp(string? ip) =>
        TryTake("verify-ip:" + (string.IsNullOrEmpty(ip) ? "unknown" : ip), MaxPerIpPerHour, TimeSpan.FromHours(1), TimeSpan.Zero);

    // Counts one email to this (normalized) address. False when it is too soon or the daily limit is reached.
    public bool TryAcquireForEmail(string normalizedEmail) =>
        TryTake("verify-email:" + Hash(normalizedEmail), MaxPerEmailPerDay, TimeSpan.FromDays(1), EmailCooldown);

    private bool TryTake(string key, int max, TimeSpan window, TimeSpan cooldown)
    {
        var now = _clock.GetUtcNow();
        lock (_gate)
        {
            var times = _cache.Get<List<DateTimeOffset>>(key) ?? new List<DateTimeOffset>();
            times.RemoveAll(t => now - t >= window);

            if (times.Count >= max || (times.Count > 0 && now - times[^1] < cooldown))
                return false;

            times.Add(now);
            _cache.Set(key, times, window);
            return true;
        }
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
