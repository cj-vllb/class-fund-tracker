using System.ComponentModel.DataAnnotations;

namespace ClassFundTracker.Models
{
    // An actual payment made toward an obligation.
    // Only contributions with Status = "Approved" count as collected money.
    public class Contribution
    {
        public int ContributionId { get; set; }

        public int ObligationId { get; set; }
        public Obligation Obligation { get; set; } = null!;

        public decimal Amount { get; set; }

        public DateOnly PaymentDate { get; set; }

        // Path or reference to the uploaded proof image (not the image itself).
        [StringLength(260)]
        public string? ProofImagePath { get; set; }

        [StringLength(500)]
        public string? Remarks { get; set; }

        // Allowed values: "Waiting for Approval", "Approved", "Rejected"
        [Required]
        [StringLength(20)]
        public string Status { get; set; } = "Waiting for Approval";

        public string SubmittedById { get; set; } = string.Empty;
        public ApplicationUser SubmittedBy { get; set; } = null!;

        // Empty until an admin approves or rejects the payment.
        public string? ReviewedById { get; set; }
        public ApplicationUser? ReviewedBy { get; set; }

        public DateTime? ReviewedAt { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        // The income transaction created when this contribution is approved.
        public FinancialTransaction? FinancialTransaction { get; set; }
    }
}