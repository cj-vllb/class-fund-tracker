using System.ComponentModel.DataAnnotations;

namespace ClassFundTracker.Models
{
    // One row of income or expense.
    // Current Balance = total Income - total Expenses.
    public class FinancialTransaction
    {
        // [Key] is needed because the name "TransactionId" does not follow
        // the EF Core convention (which would look for FinancialTransactionId).
        [Key]
        public int TransactionId { get; set; }

        public int GroupId { get; set; }
        public Group Group { get; set; } = null!;

        public int? FundId { get; set; }
        public Fund? Fund { get; set; }

        // Filled for income created from an approved contribution.
        // Null for manually recorded income and expenses.
        public int? ContributionId { get; set; }
        public Contribution? Contribution { get; set; }

        // Allowed values: "Income", "Expense"
        [Required]
        [StringLength(10)]
        public string Type { get; set; } = string.Empty;

        public decimal Amount { get; set; }

        [Required]
        [StringLength(200)]
        public string Description { get; set; } = string.Empty;

        public DateOnly TransactionDate { get; set; }

        public string RecordedById { get; set; } = string.Empty;
        public ApplicationUser RecordedBy { get; set; } = null!;

        // The person who paid (income) or who paid out of pocket (expense) for a MANUAL entry.
        // Either a group member (PaidById) or an outside name such as a donor (PaidByName), never both.
        // Both stay null for rows created from a contribution (the payer is the obligation's member)
        // and for rows that existed before this feature.
        public string? PaidById { get; set; }
        public ApplicationUser? PaidBy { get; set; }

        [StringLength(100)]
        public string? PaidByName { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}