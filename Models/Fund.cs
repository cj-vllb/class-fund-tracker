using System.ComponentModel.DataAnnotations;

namespace ClassFundTracker.Models
{
    public class Fund
    {
        public int FundId { get; set; }

        public int GroupId { get; set; }
        public Group Group { get; set; } = null!;

        public int? SemesterId { get; set; }
        public Semester? Semester { get; set; }

        [Required]
        [StringLength(100)]
        public string Name { get; set; } = string.Empty;

        [StringLength(500)]
        public string Description { get; set; } = string.Empty;

        // Optional goal for the whole fund.
        public decimal? TargetAmount { get; set; }

        // Allowed values: "OneTime", "Recurring"
        [Required]
        [StringLength(10)]
        public string ContributionType { get; set; } = "OneTime";

        // Only used when ContributionType is "Recurring".
        public decimal? AmountPerPeriod { get; set; }

        // Allowed values: "Weekly", "Monthly" (null for OneTime funds)
        [StringLength(10)]
        public string? Frequency { get; set; }

        public DateOnly? StartDate { get; set; }
        public DateOnly? EndDate { get; set; }

        // Allowed values: "Active", "Closed"
        [Required]
        [StringLength(10)]
        public string Status { get; set; } = "Active";

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public string CreatedById { get; set; } = string.Empty;
        public ApplicationUser CreatedBy { get; set; } = null!;

        public List<Obligation> Obligations { get; set; } = new List<Obligation>();
        public List<FundMember> FundMembers { get; set; } = new List<FundMember>();
        public List<FinancialTransaction> FinancialTransactions { get; set; } = new List<FinancialTransaction>();
    }
}