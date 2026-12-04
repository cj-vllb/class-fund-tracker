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

        public bool IsOwner => Role == GroupRoles.Owner;
    }
}
