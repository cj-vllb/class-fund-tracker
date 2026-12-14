using System.ComponentModel.DataAnnotations;

namespace ClassFundTracker.Models
{
    // One person's choice for ONE notification type in ONE group.
    //
    // It belongs to the membership (GroupMember = this user in this group), so a choice made in one
    // group never affects another group, and nobody else's notifications are touched.
    //
    // Only choices that differ from the default are stored: every type is on by default, so a row
    // normally means "turned off". A user who never changes anything has no rows and keeps receiving
    // exactly what they received before this feature. Restore Defaults deletes the rows.
    public class NotificationPreference
    {
        public int NotificationPreferenceId { get; set; }

        public int GroupMemberId { get; set; }
        public GroupMember GroupMember { get; set; } = null!;

        // A value from NotificationTypes, e.g. "SubclassUpdated".
        [Required]
        [StringLength(40)]
        public string Type { get; set; } = string.Empty;

        public bool IsEnabled { get; set; }

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}
