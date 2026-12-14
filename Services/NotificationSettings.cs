using ClassFundTracker.ViewModels;

namespace ClassFundTracker.Services
{
    // Who can receive a notification category, from the code that sends it (NotificationService.Add...).
    public enum NotificationAudience
    {
        Everyone,       // any active member (Owner, Admin, Member)
        Managers,       // Owner and Admins (AddForGroupManagersAsync)
        Owner,          // the Owner only (AddForGroupOwnerAsync)
        NotOwner        // Admins and Members: the Owner's role never changes
    }

    // One switch on the Notification Settings panel. A category covers one or more NotificationTypes.
    public sealed record NotificationCategory(
        string Key,
        string Label,
        string Description,
        NotificationAudience Audience,
        IReadOnlyList<string> Types,
        string? OwnerDescription = null);

    // The notification categories a person can switch on or off, per group.
    //
    // Built from the types the app really sends. NotificationTypes.AddedToGroup is NOT listed: it is
    // created at the moment someone joins, before they can open the group's settings, so there is
    // nothing to choose (and a choice left over from an earlier membership must not hide the welcome).
    public static class NotificationSettings
    {
        public static readonly IReadOnlyList<NotificationCategory> Categories = new List<NotificationCategory>
        {
            new("ContributionSubmitted", "Payments waiting for approval",
                "When a member submits a payment for you to review.",
                NotificationAudience.Managers, new[] { NotificationTypes.ContributionSubmitted }),

            new("ContributionApproved", "Payment approved",
                "When a payment you submitted is approved.",
                NotificationAudience.Everyone, new[] { NotificationTypes.ContributionApproved },
                "When a payment you submitted is approved, or an admin approves someone's payment."),

            new("ContributionRejected", "Payment rejected",
                "When a payment you submitted is rejected.",
                NotificationAudience.Everyone, new[] { NotificationTypes.ContributionRejected },
                "When a payment you submitted is rejected, or an admin rejects someone's payment."),

            new("PaymentRecorded", "Payment recorded for you",
                "When an admin records a payment for you.",
                NotificationAudience.Everyone, new[] { NotificationTypes.PaymentRecorded }),

            new("SubclassCreated", "New subclass",
                "When a subclass that includes you is created.",
                NotificationAudience.Everyone, new[] { NotificationTypes.SubclassCreated }),

            new("SubclassUpdated", "Subclass changes",
                "When a subclass's details are edited.",
                NotificationAudience.Everyone, new[] { NotificationTypes.SubclassUpdated }),

            new("MemberJoined", "Member joined",
                "When someone joins the group with the invitation code.",
                NotificationAudience.Managers, new[] { NotificationTypes.MemberJoined }),

            new("MemberLeft", "Member left",
                "When a member leaves the group.",
                NotificationAudience.Managers, new[] { NotificationTypes.MemberLeft }),

            new("MemberRemoved", "Member removed",
                "When an admin removes a member from the group.",
                NotificationAudience.Owner, new[] { NotificationTypes.MemberRemoved }),

            new("AdminRole", "Your admin role",
                "When you are made an admin, or removed as an admin.",
                NotificationAudience.NotOwner, new[] { NotificationTypes.PromotedToAdmin, NotificationTypes.RemovedAsAdmin }),
        };

        // Every type that can be switched off. Anything else is always delivered.
        public static readonly IReadOnlySet<string> ConfigurableTypes =
            Categories.SelectMany(c => c.Types).ToHashSet(StringComparer.Ordinal);

        // The categories this role can actually receive, so nobody sees switches that do nothing.
        // Uses the REAL role from the database: an Admin in Member View still gets admin notifications.
        public static IReadOnlyList<NotificationCategory> For(string role) =>
            Categories.Where(c => c.Audience switch
            {
                NotificationAudience.Everyone => true,
                NotificationAudience.Managers => role == GroupRoles.Owner || role == GroupRoles.Admin,
                NotificationAudience.Owner => role == GroupRoles.Owner,
                NotificationAudience.NotOwner => role != GroupRoles.Owner,
                _ => false
            }).ToList();

        public static string DescriptionFor(NotificationCategory category, string role) =>
            role == GroupRoles.Owner && category.OwnerDescription != null ? category.OwnerDescription : category.Description;
    }
}
