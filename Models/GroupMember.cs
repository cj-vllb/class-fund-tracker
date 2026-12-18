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

        [Required]
        [StringLength(10)]
        public string Role { get; set; } = "Member";

        public DateTime JoinedAt { get; set; } = DateTime.UtcNow;

        public bool IsActive { get; set; } = true;

        public bool IsArchived { get; set; }

        // Set when an Owner/Admin removes this person (RemoveMember), never when they leave on their own.
        // While set, Join refuses this person for THIS group only, so a removed member can't come back with the code
        // they knew. Cleared for the group when an Owner/Admin creates a new code (RegenerateJoinCode), so the NEW
        // code lets them rejoin.
        public DateTime? RemovedAt { get; set; }

        public List<Obligation> Obligations { get; set; } = new List<Obligation>();
    }
}
