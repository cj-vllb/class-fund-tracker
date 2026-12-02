using System.ComponentModel.DataAnnotations;

namespace ClassFundTracker.Models
{
    public class ActivityLog
    {
        public int ActivityLogId { get; set; }

        public int GroupId { get; set; }
        public Group Group { get; set; } = null!;

        public string UserId { get; set; } = string.Empty;
        public ApplicationUser User { get; set; } = null!;

        // Example: "Approved", "Created"
        [Required]
        [StringLength(50)]
        public string Action { get; set; } = string.Empty;

        // Example: "Contribution", "Fund"
        [Required]
        [StringLength(50)]
        public string EntityType { get; set; } = string.Empty;

        // Id of the affected record (null if not tied to one record).
        public int? EntityId { get; set; }

        [StringLength(500)]
        public string Details { get; set; } = string.Empty;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}