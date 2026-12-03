namespace ClassFundTracker.ViewModels
{
    public class GroupMemberViewModel
    {
        public string FullName { get; set; } = string.Empty;
        public string Role { get; set; } = GroupRoles.Member;
        public DateTime JoinedAt { get; set; }
    }

    public class GroupDetailsViewModel
    {
        public int GroupId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string? Category { get; set; }
        public string OwnerName { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public bool IsInTrash { get; set; }

        // The signed-in user's role in this group.
        public string CurrentUserRole { get; set; } = GroupRoles.Member;

        // Only filled for Owners and Admins. Regular members never receive the code.
        public string? JoinCode { get; set; }

        public List<GroupMemberViewModel> Members { get; set; } = new List<GroupMemberViewModel>();
    }
}
