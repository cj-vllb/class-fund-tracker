namespace ClassFundTracker.ViewModels
{
    // The only role values stored in GroupMember.Role.
    public static class GroupRoles
    {
        public const string Owner = "Owner";
        public const string Admin = "Admin";
        public const string Member = "Member";
    }

    // The choices shown in the "Category" dropdown of the Create Group form.
    public static class GroupCategories
    {
        public static readonly string[] All =
        {
            "Class",
            "Student Organization",
            "Group Projects"
        };
    }
}
