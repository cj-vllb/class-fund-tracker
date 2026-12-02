using System.ComponentModel.DataAnnotations;

namespace ClassFundTracker.Models
{
    public class GroupMember
    {
        public int GroupMemberId { get; set; }

        public int GroupId { get; set; }
        public Group Group { get; set; } = null!;

        public string UserId { get; set; } = string.Empty;
        public ApplicationUser User { get; set; } = null!;

        // Allowed values: "Owner", "Admin", "Member"
        [Required]
        [StringLength(10)]
        public string Role { get; set; } = "Member";

        public DateTime JoinedAt { get; set; } = DateTime.UtcNow;

        public bool IsActive { get; set; } = true;

        public List<Obligation> Obligations { get; set; } = new List<Obligation>();
    }
}