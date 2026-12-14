namespace ClassFundTracker.ViewModels
{
    // One row in the bell dropdown or on the Notifications page.
    public class NotificationItemViewModel
    {
        public int NotificationId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public bool IsRead { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    // The "View all" page.
    public class NotificationsPageViewModel
    {
        public List<NotificationItemViewModel> Items { get; set; } = new List<NotificationItemViewModel>();
        public int UnreadCount { get; set; }
        public int Page { get; set; } = 1;
        public int TotalPages { get; set; } = 1;
    }

    public static class NotificationFormat
    {
        // How many of the newest notifications the bell dropdown lists.
        public const int DropdownCount = 6;

        // "just now", "5 min ago", "3 h ago", "2 d ago", then a plain date. Times are stored in UTC.
        public static string TimeAgo(DateTime utc)
        {
            var span = DateTime.UtcNow - utc;
            if (span.TotalMinutes < 1) return "just now";
            if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes} min ago";
            if (span.TotalHours < 24) return $"{(int)span.TotalHours} h ago";
            if (span.TotalDays < 7) return $"{(int)span.TotalDays} d ago";
            return utc.ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture);
        }

        // The badge on the bell: 1-99, then "99+".
        public static string Badge(int count) => count > 99 ? "99+" : count.ToString();
    }
}
