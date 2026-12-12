namespace ClassFundTracker.Services;

// One place for the Trash retention rule so the UI, the controller and the background cleanup agree.
public static class TrashPolicy
{
    public const int RetentionDays = 30;

    public static DateTime PurgeAfter(DateTime deletedAtUtc) => deletedAtUtc.AddDays(RetentionDays);

    public static bool IsExpired(DateTime deletedAtUtc, DateTime? nowUtc = null) =>
        (nowUtc ?? DateTime.UtcNow) >= PurgeAfter(deletedAtUtc);

    // Whole days left, rounded up, never below 0.
    public static int DaysRemaining(DateTime deletedAtUtc, DateTime? nowUtc = null)
    {
        var left = PurgeAfter(deletedAtUtc) - (nowUtc ?? DateTime.UtcNow);
        return left <= TimeSpan.Zero ? 0 : (int)Math.Ceiling(left.TotalDays);
    }

    public static int DaysSinceDeleted(DateTime deletedAtUtc, DateTime? nowUtc = null) =>
        Math.Max(0, (int)Math.Floor(((nowUtc ?? DateTime.UtcNow) - deletedAtUtc).TotalDays));
}
