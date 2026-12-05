using System.ComponentModel.DataAnnotations;

namespace ClassFundTracker.Models
{
    // One in-app notification for ONE user about ONE group.
    // A single event that concerns several people creates one row per recipient.
    public class Notification
    {
        public int NotificationId { get; set; }

        // The recipient. Only this user can see or open the notification.
        public string UserId { get; set; } = string.Empty;
        public ApplicationUser User { get; set; } = null!;

        // The group the event belongs to (every notification is group-specific).
        public int GroupId { get; set; }
        public Group Group { get; set; } = null!;

        // Example: "ContributionApproved" (see NotificationTypes).
        [Required]
        [StringLength(40)]
        public string Type { get; set; } = string.Empty;

        [Required]
        [StringLength(100)]
        public string Title { get; set; } = string.Empty;

        [Required]
        [StringLength(400)]
        public string Message { get; set; } = string.Empty;

        // Local path of the page to open when the notification is clicked. Optional.
        [StringLength(300)]
        public string? LinkUrl { get; set; }

        public bool IsRead { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? ReadAt { get; set; }
    }
}
