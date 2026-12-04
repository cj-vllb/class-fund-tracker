using System.ComponentModel.DataAnnotations;

namespace ClassFundTracker.Models
{
    public class Group
    {
        public int GroupId { get; set; }

        [Required]
        [StringLength(100)]
        public string Name { get; set; } = string.Empty;

        [StringLength(500)]
        public string Description { get; set; } = string.Empty;

        // Members type this code to join the group. Must be unique.
        [Required]
        [StringLength(20)]
        public string JoinCode { get; set; } = string.Empty;

        [StringLength(30)]
        public string? Category { get; set; }

        public DateTime? DeletedAt { get; set; }

        public string OwnerId { get; set; } = string.Empty;
        public ApplicationUser Owner { get; set; } = null!;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public List<GroupMember> Members { get; set; } = new List<GroupMember>();
        public List<Semester> Semesters { get; set; } = new List<Semester>();
        public List<Fund> Funds { get; set; } = new List<Fund>();
        public List<FinancialTransaction> FinancialTransactions { get; set; } = new List<FinancialTransaction>();
        public List<ActivityLog> ActivityLogs { get; set; } = new List<ActivityLog>();
    }
}
