namespace ClassFundTracker.ViewModels
{
    // One card in "My Group", "Archived" or "Trash".
    public class GroupCardViewModel
    {
        public int GroupId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string OwnerName { get; set; } = string.Empty;

        // The signed-in user's role in this group.
        public string Role { get; set; } = GroupRoles.Member;

        // Owner's profile picture, relative to wwwroot (null = fallback avatar).
        public string? OwnerImagePath { get; set; }

        // Trash only: when the group was moved to Trash and whether it holds financial records.
        public DateTime? DeletedAt { get; set; }
        public bool HasFinancialRecords { get; set; }

        public bool IsOwner => Role == GroupRoles.Owner;
    }
}
