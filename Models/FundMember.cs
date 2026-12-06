namespace ClassFundTracker.Models
{
    // Which group members are INVOLVED in a Subclass (Fund).
    // A Subclass with at least one FundMember row only involves those members.
    // A Subclass with no rows (created before "Select Members" existed) involves every active member.
    public class FundMember
    {
        public int FundMemberId { get; set; }

        public int FundId { get; set; }
        public Fund Fund { get; set; } = null!;

        public int GroupMemberId { get; set; }
        public GroupMember GroupMember { get; set; } = null!;
    }
}
