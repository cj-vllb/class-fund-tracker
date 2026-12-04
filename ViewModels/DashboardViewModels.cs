using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace ClassFundTracker.ViewModels
{
    // Small helpers so every page shows money the same way ("P 1,200.00").
    public static class DashboardFormat
    {
        public static string Money(decimal amount) =>
            "P " + amount.ToString("N2", CultureInfo.InvariantCulture);

        public static string MoneyOrDash(decimal? amount) =>
            amount.HasValue ? Money(amount.Value) : "\u2014";
    }

    // The grey header band at the top of every dashboard page.
    public class DashboardBannerViewModel
    {
        public string Title { get; set; } = string.Empty;
        public string Subtitle { get; set; } = string.Empty;
        public decimal TotalFunds { get; set; }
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

    // Used by both the Admin and the Member dashboard.
    public class DashboardViewModel
    {
        public int GroupId { get; set; }
        public string GroupName { get; set; } = string.Empty;
        public string OwnerName { get; set; } = string.Empty;
        public string Role { get; set; } = GroupRoles.Member;
        public bool IsAdmin { get; set; }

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

        public List<SubclassCardViewModel> Subclasses { get; set; } = new List<SubclassCardViewModel>();
    }

    // One row of the "Member Contribution List" popup.
    public class SubclassMemberRowViewModel
    {
        public string Name { get; set; } = string.Empty;

        // null when no amount has been set for this Subclass yet.
        public decimal? AmountToPay { get; set; }
        public decimal? AmountLeft { get; set; }

        // "paid", "partial", "unpaid" or "none" (no amount set).
        public string StatusKey { get; set; } = "none";
        public string StatusLabel { get; set; } = "\u2014";
    }

    public class SubclassDetailsViewModel
    {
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

    // ----- Class sidebar pages: People, History, Summary -----

    public class PersonRowViewModel
    {
        public string Name { get; set; } = string.Empty;
        public string? Email { get; set; }
        public string Role { get; set; } = GroupRoles.Member;
        public DateTime JoinedAt { get; set; }
    }

    public class PeopleViewModel
    {
        public int GroupId { get; set; }
        public string GroupName { get; set; } = string.Empty;
        public string OwnerName { get; set; } = string.Empty;
        public bool IsAdmin { get; set; }

        // Only filled for admins. Members never see it.
        public string? JoinCode { get; set; }

        public decimal TotalFunds { get; set; }
        public List<PersonRowViewModel> People { get; set; } = new List<PersonRowViewModel>();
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
