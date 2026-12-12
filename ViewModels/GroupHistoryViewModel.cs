namespace ClassFundTracker.ViewModels
{
    public class GroupHistoryItemViewModel
    {
        public string GroupName { get; set; } = string.Empty;
        public string UserName { get; set; } = string.Empty;
        public string Action { get; set; } = string.Empty;
        public string Details { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
    }

    // One line of the signed-in user's personal Transactions page.
    public class MyTransactionRowViewModel
    {
        // "Payment" = a payment made toward the user's own obligation.
        // "Review"  = a payment the user approved or rejected as an Admin/Owner.
        public string Kind { get; set; } = "Payment";
        public int GroupId { get; set; }
        public string GroupName { get; set; } = string.Empty;
        public string FundName { get; set; } = string.Empty;
        public string? PersonName { get; set; }          // whose payment (Review rows)
        public decimal Amount { get; set; }
        public string Status { get; set; } = string.Empty;
        public DateOnly PaymentDate { get; set; }
        public DateTime When { get; set; }               // UTC: submitted (Payment) or reviewed (Review)
    }

    public class GroupHistoryViewModel
    {
        public List<GroupHistoryItemViewModel> Items { get; set; } = new List<GroupHistoryItemViewModel>();

        // Personal transactions across every group the user is an active member of.
        public List<MyTransactionRowViewModel> Transactions { get; set; } = new List<MyTransactionRowViewModel>();
        public List<KeyValuePair<int, string>> GroupChoices { get; set; } = new List<KeyValuePair<int, string>>();
        public string? Search { get; set; }
        public string? Status { get; set; }
        public int? GroupId { get; set; }
        public string? Kind { get; set; }
    }
}
