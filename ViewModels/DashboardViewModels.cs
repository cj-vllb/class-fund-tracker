using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace ClassFundTracker.ViewModels
{
    // Small helpers so every page shows money the same way ("₱1,200.00").
    public static class DashboardFormat
    {
        public static string Money(decimal amount) =>
            "\u20B1" + amount.ToString("N2", CultureInfo.InvariantCulture);

        public static string MoneyOrDash(decimal? amount) =>
            amount.HasValue ? Money(amount.Value) : "\u2014";
    }

    // The grey header band at the top of every dashboard page.
    public class DashboardBannerViewModel
    {
        public string Title { get; set; } = string.Empty;
        public string Subtitle { get; set; } = string.Empty;
        public decimal TotalFunds { get; set; }

        // Extra figures shown inside the big summary card (label, already formatted value).
        public List<KeyValuePair<string, string>> Stats { get; set; } = new List<KeyValuePair<string, string>>();
        public string? StatsLabel { get; set; }

        // Dashboard summary box only: show the owner's picture (or the default avatar) beside the owner name.
        public bool ShowOwnerAvatar { get; set; }
        public string? OwnerImageUrl { get; set; }
    }

    // One Subclass card. A "Subclass" is the existing Fund entity.
    public class SubclassCardViewModel
    {
        public int FundId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public decimal? TargetAmount { get; set; }
        public string? SemesterName { get; set; }
        public string Status { get; set; } = string.Empty;

        // Income minus expenses recorded against this Subclass.
        public decimal TotalFunds { get; set; }
    }

    // Admin dashboard, "Archived Subclasses": a Subclass removed with its financial history kept.
    // Every figure comes from the records that still exist; nothing here is stored.
    public class ArchivedSubclassViewModel
    {
        public int FundId { get; set; }
        public string Name { get; set; } = string.Empty;

        // When it was archived (from the activity history); null if that entry can't be found.
        public DateTime? ArchivedAt { get; set; }

        // Approved payments into it (the money it collected).
        public decimal Collected { get; set; }

        // Income minus expenses recorded against it, the same figure as an active Subclass card's "Total Funds".
        public decimal TotalFunds { get; set; }

        // What "Delete permanently" would remove: all payments (any status) and ledger rows of this Subclass.
        public int PaymentCount { get; set; }
        public int LedgerEntryCount { get; set; }
    }

    // The "Delete permanently" form, shared by the Subclass page popup and the Archived Subclasses popups.
    public class SubclassPermanentDeleteViewModel
    {
        public int FundId { get; set; }
        public string Name { get; set; } = string.Empty;
        public int PaymentCount { get; set; }
        public int LedgerEntryCount { get; set; }
        public string Title { get; set; } = "Delete subclass and all of its records";
    }

    // Used by both the Admin and the Member dashboard.
    public class DashboardViewModel
    {
        // Admin View only: Subclasses removed with their history kept (not part of Subclasses / SubclassCount).
        public List<ArchivedSubclassViewModel> ArchivedSubclasses { get; set; } = new List<ArchivedSubclassViewModel>();

        // Admin View only: the group's active members, for the Create Subclass "Select Members" popup.
        public List<MemberPickRowViewModel> PickerMembers { get; set; } = new List<MemberPickRowViewModel>();

        public int GroupId { get; set; }
        public string GroupName { get; set; } = string.Empty;
        public string OwnerName { get; set; } = string.Empty;
        public string Role { get; set; } = GroupRoles.Member;
        public bool IsAdmin { get; set; }

        // Owner's profile picture path (relative to wwwroot). Null = default avatar.
        public string? OwnerImagePath { get; set; }

        public string? Search { get; set; }

        // "name_asc" or "name_desc".
        public string Sort { get; set; } = "name_asc";

        // How many Subclasses the group has, ignoring the search box.
        public int SubclassCount { get; set; }

        // ----- Admin overview (group-wide, from FinancialTransactions) -----
        public decimal TotalFunds { get; set; }
        public decimal TotalIncome { get; set; }
        public decimal TotalExpenses { get; set; }

        // ----- Member overview (only the signed-in member's own obligations) -----
        public decimal MyTotalContribution { get; set; }
        public decimal AmountLeftToPay { get; set; }
        public decimal WaitingForApproval { get; set; }

        // ----- Admin overview, group-wide (real records only) -----
        public int MemberCount { get; set; }

        public List<SubclassCardViewModel> Subclasses { get; set; } = new List<SubclassCardViewModel>();
    }

    // One row of the "Member Contribution List" popup.
    // One row of the "Select Members" popup (Create / Edit Subclass).
    public class MemberPickRowViewModel
    {
        public int GroupMemberId { get; set; }
        public string Name { get; set; } = string.Empty;
        public bool Selected { get; set; }

        // True when the member already has payment records in this Subclass: they stay in it.
        public bool Locked { get; set; }
    }

    public class SubclassMemberRowViewModel
    {
        // GroupMember.GroupMemberId. Used by the admin "View / Manage" link.
        public int MemberId { get; set; }

        public string Name { get; set; } = string.Empty;

        // null when no amount has been set for this Subclass yet.
        public decimal? AmountToPay { get; set; }

        // Approved payments only.
        public decimal AmountPaid { get; set; }
        public decimal? AmountLeft { get; set; }

        // Submitted but not yet approved. Shown next to the status, never instead of it.
        public decimal PendingAmount { get; set; }
        public bool HasPending => PendingAmount > 0m;

        // "paid", "partial", "waiting", "unpaid" or "none" (no amount set).
        public string StatusKey { get; set; } = "none";
        public string StatusLabel { get; set; } = "\u2014";

        // Admin View checkbox. Checked (and locked) once the member has paid in full.
        public bool IsPaid => StatusKey == "paid";

        // true when ticking the box may record the remaining balance as a payment.
        public bool CanMarkPaid { get; set; }

        // Why the box is locked (shown as its tooltip), or null when it can be ticked.
        public string? MarkPaidNote { get; set; }
    }

    // The values stored in Fund.Frequency, shown as "Contribution Frequency" in the Subclass forms.
    // "OneTime" is not stored: a one-time Subclass keeps Frequency empty, as the Fund model says.
    // Choosing a frequency only labels the Subclass. No recurring payments are generated.
    public static class SubclassFrequency
    {
        public const string OneTime = "OneTime";

        public static readonly IReadOnlyList<(string Value, string Label)> Options = new List<(string Value, string Label)>
        {
            (OneTime, "One-time"),
            ("Weekly", "Weekly"),
            ("Monthly", "Monthly"),
            ("Quarterly", "Quarterly"),
            ("Yearly", "Yearly")
        };

        // Returns the matching value, or null when the text is not one of the options.
        public static string? Normalize(string? text)
        {
            var wanted = string.IsNullOrWhiteSpace(text) ? OneTime : text.Trim();
            foreach (var option in Options)
            {
                if (string.Equals(option.Value, wanted, StringComparison.Ordinal))
                {
                    return option.Value;
                }
            }

            return null;
        }

        // The value for the dropdown, from what is stored on the Fund.
        public static string FromFund(string? frequency) =>
            Normalize(frequency) ?? OneTime;

        public static string Label(string? frequency)
        {
            var value = FromFund(frequency);
            foreach (var option in Options)
            {
                if (option.Value == value)
                {
                    return option.Label;
                }
            }

            return "One-time";
        }
    }

    public class SubclassDetailsViewModel
    {
        // Admin View only: the group's active members with this Subclass's current selection (Edit popup).
        public List<MemberPickRowViewModel> PickerMembers { get; set; } = new List<MemberPickRowViewModel>();

        public int FundId { get; set; }
        public int GroupId { get; set; }
        public string GroupName { get; set; } = string.Empty;
        public bool IsAdmin { get; set; }

        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string ContributionType { get; set; } = "OneTime";
        public string? Frequency { get; set; }
        public decimal? TargetAmount { get; set; }
        public decimal? AmountPerPeriod { get; set; }
        public DateOnly? EndDate { get; set; }
        public string Status { get; set; } = string.Empty;
        public string? SemesterName { get; set; }

        // What each member is expected to pay (see DashboardController for how it is found).
        public decimal? AmountPerMember { get; set; }

        // Approved contributions for this Subclass (all members together).
        public decimal Collected { get; set; }

        // Contributions of this Subclass waiting for an admin decision (filled in Admin View only).
        public int PendingCount { get; set; }

        // Admin View, Delete Subclass popup: all payments (any status) and ledger rows that belong to this Subclass.
        public int RecordContributionCount { get; set; }
        public int RecordTransactionCount { get; set; }

        // Removed with "keep financial history": read-only, not listed, no new payments.
        public bool IsArchived => Status == "Archived";

        // Income minus expenses recorded against this Subclass.
        public decimal TotalFunds { get; set; }

        // ----- The signed-in member's own payment for this Subclass -----
        public decimal? MyAmountToPay { get; set; }
        public decimal MyPaid { get; set; }
        public decimal MyWaiting { get; set; }
        public string MyStatusKey { get; set; } = "none";
        public string MyStatusLabel { get; set; } = "\u2014";
        public bool CanAddContribution { get; set; }

        // Shown under the disabled button so the member knows why it is disabled.
        public string? AddContributionNote { get; set; }

        public decimal? MyAmountLeft =>
            MyAmountToPay.HasValue ? Math.Max(0m, MyAmountToPay.Value - MyPaid) : null;

        // The most the member may still submit (approved + waiting payments are both counted).
        public decimal MyMaxSubmittable =>
            MyAmountToPay.HasValue ? Math.Max(0m, MyAmountToPay.Value - MyPaid - MyWaiting) : 0m;

        public List<SubclassMemberRowViewModel> Members { get; set; } = new List<SubclassMemberRowViewModel>();

        public decimal? RemainingToCollect =>
            TargetAmount.HasValue ? Math.Max(0m, TargetAmount.Value - Collected) : null;

        public string FrequencyLabel => SubclassFrequency.Label(Frequency);

        public string ContributionTypeLabel =>
            ContributionType == "Recurring"
                ? (string.IsNullOrEmpty(Frequency) ? "Recurring" : $"Recurring ({Frequency})")
                : "One-time";
    }

    public class CreateSubclassViewModel
    {
        // Only used to find the group. The server re-checks membership and role.
        public int GroupId { get; set; }

        [Required(ErrorMessage = "Enter a title for the subclass.")]
        [StringLength(100, ErrorMessage = "Title can be at most 100 characters.")]
        [Display(Name = "Title")]
        public string Name { get; set; } = string.Empty;

        [StringLength(500, ErrorMessage = "Description can be at most 500 characters.")]
        [Display(Name = "Short Description")]
        public string? Description { get; set; }

        // Fund.Frequency: "OneTime" (stored as empty), "Weekly", "Monthly", "Quarterly" or "Yearly".
        // It only labels the Subclass; no recurring payments are generated.
        [Display(Name = "Contribution Frequency")]
        public string? Frequency { get; set; } = SubclassFrequency.OneTime;

        // Money and date arrive as text and are parsed with the invariant culture on the server.
        [Display(Name = "Amount per Member (₱)")]
        public string? AmountPerMember { get; set; }

        [Display(Name = "Target Amount (₱)")]
        public string? TargetAmount { get; set; }

        // Fund.EndDate, shown as "Due Date".
        [Display(Name = "Due Date")]
        public string? DueDate { get; set; }

        // GroupMemberIds ticked in the "Select Members" popup. null/empty = nobody chosen.
        public List<int>? MemberIds { get; set; }

        // "Active" or "Closed".
        [Display(Name = "Status")]
        public string? Status { get; set; } = "Active";
    }

    // The "Add Contribution" popup. Amount and date arrive as text and are parsed with the
    // invariant culture on the server, so the result never depends on the server's regional settings.
    public class AddContributionViewModel
    {
        // Only used to find the Subclass. The server re-checks membership.
        public int FundId { get; set; }

        [Required(ErrorMessage = "Enter the amount you are paying.")]
        [Display(Name = "Amount to pay (P)")]
        public string? Amount { get; set; }

        [Required(ErrorMessage = "Choose the date you paid.")]
        [Display(Name = "Date")]
        public string? PaymentDate { get; set; }

        // Optional screenshot or photo (JPG, PNG, GIF or WEBP, up to 5 MB).
        public IFormFile? Proof { get; set; }

        [StringLength(500, ErrorMessage = "Reference can be at most 500 characters.")]
        [Display(Name = "Reference")]
        public string? Reference { get; set; }
    }

    // The "Edit Subclass" popup (Admin View). Money and date arrive as text and are parsed with
    // the invariant culture on the server, the same way the Add Contribution popup does it.
    public class EditSubclassViewModel
    {
        // Only used to find the Subclass. The server re-checks membership and role.
        public int FundId { get; set; }

        [Required(ErrorMessage = "Enter a title for the subclass.")]
        [StringLength(100, ErrorMessage = "Title can be at most 100 characters.")]
        [Display(Name = "Title")]
        public string Name { get; set; } = string.Empty;

        [StringLength(500, ErrorMessage = "Description can be at most 500 characters.")]
        [Display(Name = "Short Description")]
        public string? Description { get; set; }

        // What each member must pay (Fund.AmountPerPeriod for a one-time Subclass).
        [Display(Name = "Amount per Member (P)")]
        public string? AmountPerMember { get; set; }

        [Display(Name = "Target Amount (P)")]
        public string? TargetAmount { get; set; }

        // Fund.EndDate, shown as "Due Date".
        [Display(Name = "Due Date")]
        public string? DueDate { get; set; }

        // Fund.Frequency: "OneTime" (stored as empty), "Weekly", "Monthly", "Quarterly" or "Yearly".
        [Display(Name = "Contribution Frequency")]
        public string? Frequency { get; set; }

        // GroupMemberIds ticked in the "Select Members" popup. null/empty = nobody chosen.
        public List<int>? MemberIds { get; set; }

        // "Active" or "Closed".
        [Display(Name = "Status")]
        public string? Status { get; set; }
    }

    // The checkbox in the Member Contribution List (Admin View): records the member's remaining
    // balance as one payment.
    public class MarkPaidViewModel
    {
        // Only used to find the Subclass and the member. The server re-checks everything.
        public int FundId { get; set; }
        public int GroupMemberId { get; set; }

        // The remaining balance the admin saw when ticking the box. If it has changed since
        // (another payment was recorded or approved), nothing is recorded.
        public string? AmountLeft { get; set; }

        // The admin's own "today" (yyyy-MM-dd), sent by the page. Empty means today in UTC.
        public string? PaymentDate { get; set; }
    }

    // The "Record Payment" popup on the member contribution page (Admin View only).
    public class RecordPaymentViewModel
    {
        // Only used to find the Subclass and the member. The server re-checks everything.
        public int FundId { get; set; }
        public int GroupMemberId { get; set; }

        [Required(ErrorMessage = "Enter the amount received.")]
        [Display(Name = "Amount received (P)")]
        public string? Amount { get; set; }

        [Required(ErrorMessage = "Choose the date the payment was received.")]
        [Display(Name = "Date")]
        public string? PaymentDate { get; set; }

        [StringLength(500, ErrorMessage = "Reference can be at most 500 characters.")]
        [Display(Name = "Reference")]
        public string? Reference { get; set; }
    }

    // One payment in a member's history for one Subclass.
    public class PaymentHistoryRowViewModel
    {
        public int ContributionId { get; set; }
        public DateOnly PaymentDate { get; set; }
        public decimal Amount { get; set; }

        // "Waiting for Approval", "Approved" or "Rejected".
        public string Status { get; set; } = string.Empty;
        public string? Reference { get; set; }
        public bool HasProof { get; set; }

        public string SubmittedByName { get; set; } = string.Empty;

        // false when an admin recorded the payment on the member's behalf.
        public bool SubmittedByMember { get; set; }

        public string? ReviewedByName { get; set; }
        public DateTime? ReviewedAt { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    // Admin page: one member's payments for one Subclass.
    public class MemberContributionViewModel
    {
        public int FundId { get; set; }
        public int GroupId { get; set; }
        public int GroupMemberId { get; set; }

        public string GroupName { get; set; } = string.Empty;
        public string SubclassName { get; set; } = string.Empty;
        public string MemberName { get; set; } = string.Empty;
        public string SubclassStatus { get; set; } = string.Empty;

        // ----- Fund information shown at the top of the member page -----
        public string SubclassDescription { get; set; } = string.Empty;
        public string ContributionType { get; set; } = "OneTime";
        public DateOnly? DueDate { get; set; }
        public decimal? TargetAmount { get; set; }
        public decimal? AmountPerMember { get; set; }
        // Approved payments of ALL members for this Subclass.
        public decimal Collected { get; set; }
        public decimal? RemainingToCollect =>
            TargetAmount.HasValue ? Math.Max(0m, TargetAmount.Value - Collected) : null;

        // Income minus expenses recorded against this Subclass (for the banner).
        public decimal TotalFunds { get; set; }

        // null when no amount has been set for this Subclass yet.
        public decimal? AmountToPay { get; set; }

        // Approved payments only.
        public decimal AmountPaid { get; set; }

        // Submitted, not yet approved.
        public decimal PendingAmount { get; set; }

        public decimal? RemainingBalance =>
            AmountToPay.HasValue ? Math.Max(0m, AmountToPay.Value - AmountPaid) : null;

        // The most an admin may record now (approved and pending payments both count).
        public decimal MaxRecordable =>
            AmountToPay.HasValue ? Math.Max(0m, AmountToPay.Value - AmountPaid - PendingAmount) : 0m;

        public string StatusKey { get; set; } = "none";
        public string StatusLabel { get; set; } = "\u2014";

        public bool CanRecordPayment { get; set; }

        // Shown under the disabled button so the admin knows why it is disabled.
        public string? RecordPaymentNote { get; set; }

        public List<PaymentHistoryRowViewModel> Payments { get; set; } = new List<PaymentHistoryRowViewModel>();
    }

    // The Admin | Member switch in the dashboard header.
    public class ViewToggleViewModel
    {
        public int GroupId { get; set; }
        public bool IsMemberView { get; set; }

        // Where to come back to after switching (a local URL, or null for the dashboard).
        public string? ReturnUrl { get; set; }
    }

    // Which view an Owner/Admin has chosen for a group. It is only a display preference kept in a
    // cookie: it can switch an Owner/Admin DOWN to the Member View, it never grants anything, and
    // every permission check still uses the role stored in GroupMember.Role.
    public static class DashboardViewMode
    {
        public const string Admin = "admin";
        public const string Member = "member";

        public static string CookieName(int groupId) =>
            "cft_view_" + groupId.ToString(CultureInfo.InvariantCulture);

        public static bool IsMemberView(HttpRequest request, int groupId) =>
            request.Cookies.TryGetValue(CookieName(groupId), out var value)
            && string.Equals(value, Member, StringComparison.Ordinal);
    }

    // ----- Class sidebar pages: People, History, Summary -----

    public class PersonRowViewModel
    {
        public int GroupMemberId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Role { get; set; } = GroupRoles.Member;
        public DateTime JoinedAt { get; set; }

        // Web path of the uploaded profile picture (e.g. "/uploads/profiles/..."). Null = default avatar.
        public string? ImageUrl { get; set; }

        // True for the signed-in user, so the list can show "(You)".
        public bool IsCurrentUser { get; set; }

        // True when the signed-in user may remove THIS person (shows the Remove button; the server checks again).
        public bool CanRemove { get; set; }
    }

    // One block of the People page: a heading ("Owner", "Admins", "Members") and its people.
    public class PeopleSectionViewModel
    {
        public string Title { get; set; } = string.Empty;
        public List<PersonRowViewModel> People { get; set; } = new List<PersonRowViewModel>();
    }

    public class PeopleViewModel
    {
        public int GroupId { get; set; }
        public string GroupName { get; set; } = string.Empty;
        public string OwnerName { get; set; } = string.Empty;
        public bool IsAdmin { get; set; }

        // The signed-in user's real role in this group (not the Admin | Member view switch).
        public string CurrentRole { get; set; } = GroupRoles.Member;

        // Anyone except the Owner can leave. The Owner can't while they still own the group.
        public bool CanLeave => CurrentRole != GroupRoles.Owner;

        // Only the Owner can remove an administrator's role (the boxes are locked for Admins).
        public bool CanDemoteAdmins => CurrentRole == GroupRoles.Owner;

        // Only filled for admins. Members never see it.
        public string? JoinCode { get; set; }

        public decimal TotalFunds { get; set; }

        // The three sections. They only hold people that match the search.
        public List<PersonRowViewModel> Owners { get; set; } = new List<PersonRowViewModel>();
        public List<PersonRowViewModel> Admins { get; set; } = new List<PersonRowViewModel>();
        public List<PersonRowViewModel> Members { get; set; } = new List<PersonRowViewModel>();

        // The search text and sort in use: "name_asc" (default), "name_desc", "joined_new", "joined_old".
        public string? Search { get; set; }
        public string Sort { get; set; } = "name_asc";

        // Names of EVERY active member of this group (ignoring the search). Feeds the search suggestions.
        public List<string> AllNames { get; set; } = new List<string>();

        public int ShownCount => Owners.Count + Admins.Count + Members.Count;

        // Add Admin: true when the signed-in user's REAL role is Owner/Admin (not just the Admin view).
        public bool CanAddAdmin { get; set; }

        // Active Members and Admins (never the Owner), ignoring the search box. Role == Admin means the box is checked.
        // Only filled when CanAddAdmin.
        public List<PersonRowViewModel> AdminCandidates { get; set; } = new List<PersonRowViewModel>();
    }

    public class ClassHistoryViewModel
    {
        public int GroupId { get; set; }
        public string GroupName { get; set; } = string.Empty;
        public string OwnerName { get; set; } = string.Empty;
        public bool IsAdmin { get; set; }
        public decimal TotalFunds { get; set; }
        public List<GroupHistoryItemViewModel> Items { get; set; } = new List<GroupHistoryItemViewModel>();
    }

    public class SummaryTransactionViewModel
    {
        public DateOnly Date { get; set; }
        public string Description { get; set; } = string.Empty;
        public string? SubclassName { get; set; }
        public string Type { get; set; } = string.Empty;
        public decimal Amount { get; set; }
    }

    public class ClassSummaryViewModel
    {
        public int GroupId { get; set; }
        public string GroupName { get; set; } = string.Empty;
        public string OwnerName { get; set; } = string.Empty;
        public bool IsAdmin { get; set; }

        public decimal TotalIncome { get; set; }
        public decimal TotalExpenses { get; set; }
        public decimal TotalFunds { get; set; }

        // Contributions waiting for an admin decision (admins only).
        public int PendingContributions { get; set; }

        public List<SubclassCardViewModel> Subclasses { get; set; } = new List<SubclassCardViewModel>();
        public List<SummaryTransactionViewModel> Recent { get; set; } = new List<SummaryTransactionViewModel>();
    }
}
