namespace ClassFundTracker.Models
{
    // The TOTAL amount one member is expected to pay for one fund.
    // Example: P5 weekly for 12 weeks -> ExpectedAmount = 60.
    // Paid amount and remaining balance are NOT stored; they are calculated
    // from the approved contributions.
    public class Obligation
    {
        public int ObligationId { get; set; }

        public int FundId { get; set; }
        public Fund Fund { get; set; } = null!;

        public int GroupMemberId { get; set; }
        public GroupMember GroupMember { get; set; } = null!;

        public decimal ExpectedAmount { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public List<Contribution> Contributions { get; set; } = new List<Contribution>();
    }
}