using System.Globalization;

namespace ClassFundTracker.ViewModels;

public class HistoryOptionViewModel
{
    public string Value { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
}

// The page shell. The table loads afterwards through fetch + JSON.
// IsAdmin is the DISPLAY view (respects the Admin | Member switch); permissions are re-checked on the server.
public class HistoryPageViewModel
{
    public int GroupId { get; set; }
    public string GroupName { get; set; } = string.Empty;
    public string OwnerName { get; set; } = string.Empty;
    public bool IsAdmin { get; set; }
    public decimal TotalFunds { get; set; }

    // Today in Philippine time, yyyy-MM-dd (default and maximum of the Date field).
    public string TodayIso { get; set; } = string.Empty;

    // Every Subclass (Fund) of the group, for the filter dropdown.
    public List<HistoryOptionViewModel> Subclasses { get; set; } = new List<HistoryOptionViewModel>();

    // Admins only: Active Subclasses (Add popup) and active members (the "Name" list).
    public List<HistoryOptionViewModel> ActiveSubclasses { get; set; } = new List<HistoryOptionViewModel>();
    public List<HistoryOptionViewModel> Members { get; set; } = new List<HistoryOptionViewModel>();
}

public class HistoryRowViewModel
{
    public int Id { get; set; }
    public string Date { get; set; } = string.Empty;       // "Nov 28, 2026"
    public string Name { get; set; } = string.Empty;
    public string? Subclass { get; set; }
    public string Type { get; set; } = string.Empty;       // "Income" or "Expense"
    public decimal Amount { get; set; }
}

public class HistoryResultViewModel
{
    public List<HistoryRowViewModel> Rows { get; set; } = new List<HistoryRowViewModel>();
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalCount { get; set; }
    public int TotalPages { get; set; }
}

// Posted by history.js (Add Income / Add Expense). Everything is re-validated on the server.
public class AddTransactionViewModel
{
    // Only used to find the group. The server re-checks membership and role.
    public int GroupId { get; set; }

    // "Income" or "Expense".
    public string? Type { get; set; }

    // Text, parsed with the invariant culture on the server.
    public string? Amount { get; set; }

    // A GroupMemberId, or "other" (then PaidByName is used).
    public string? Payer { get; set; }
    public string? PaidByName { get; set; }

    public string? Description { get; set; }

    // yyyy-MM-dd
    public string? Date { get; set; }

    // Optional Subclass (Fund) id; text so an empty choice binds cleanly.
    public string? FundId { get; set; }
}
