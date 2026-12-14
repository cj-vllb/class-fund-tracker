namespace ClassFundTracker.ViewModels;

// ----- Summary -----

// The page shell. The numbers are loaded afterwards by summary.js (fetch + JSON).
public class SummaryPageViewModel
{
    public int GroupId { get; set; }
    public string GroupName { get; set; } = string.Empty;
    public string OwnerName { get; set; } = string.Empty;
    public bool IsAdmin { get; set; }
    public decimal TotalFunds { get; set; }
}

// One row of the "Fund Record" table (a "Subclass" is a Fund).
public class SummaryFundRowViewModel
{
    public int FundId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal TotalExpected { get; set; }
    public decimal TotalExpense { get; set; }   // expenses recorded against this fund, up to the end of the period
    public decimal Collected { get; set; }
    public decimal LeftToCollect { get; set; }
    public int MembersFullyPaid { get; set; }
    public int MemberCount { get; set; }
}

// Everything the Summary page (and the CSV download) shows for one period.
public class SummaryResultViewModel
{
    // "week", "month", "lastmonth", "year" or "custom".
    public string Period { get; set; } = "week";
    public string From { get; set; } = string.Empty;       // yyyy-MM-dd
    public string To { get; set; } = string.Empty;         // yyyy-MM-dd
    public string RangeLabel { get; set; } = string.Empty; // "Nov 29, 2026 - Dec 5, 2026"

    // "day" or "month": what one bar of the chart stands for.
    public string Granularity { get; set; } = "day";

    public decimal CurrentBalance { get; set; }      // all time, as of today
    public decimal TotalContribution { get; set; }   // income inside the period
    public decimal TotalExpense { get; set; }        // expenses inside the period
    public decimal LeftToCollect { get; set; }       // all time, as of today

    public List<string> Labels { get; set; } = new List<string>();
    public List<decimal> Contributions { get; set; } = new List<decimal>();
    public List<decimal> Expenses { get; set; } = new List<decimal>();

    public List<SummaryFundRowViewModel> Funds { get; set; } = new List<SummaryFundRowViewModel>();
}

// ----- Class Details -----

public class ClassDetailsViewModel
{
    public int GroupId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Section { get; set; }
    public string? Category { get; set; }
    public string Description { get; set; } = string.Empty;

    public string? AcademicYear { get; set; }
    public string? SemesterName { get; set; }

    // What is stored on the group itself (prefills the edit form).
    public string? ManualAcademicYear { get; set; }
    public string? ManualSemester { get; set; }

    public string OwnerName { get; set; } = string.Empty;
    public int MemberCount { get; set; }
    public decimal TotalFunds { get; set; }

    // Only filled for Owners and Admins (same rule as the rest of the app).
    public string? JoinCode { get; set; }

    // Owners and Admins only.
    public bool CanEdit { get; set; }

    // The signed-in user's own notification choices for this group (every member has these).
    public NotificationSettingsViewModel NotificationSettings { get; set; } = new();
}

// The Notification Settings panel on the Details page: only the categories this person can receive.
public class NotificationSettingsViewModel
{
    public int GroupId { get; set; }
    public List<NotificationSettingItemViewModel> Items { get; set; } = new();

    // False while every switch is still at its default (nothing stored).
    public bool IsCustomized { get; set; }
}

public class NotificationSettingItemViewModel
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool Enabled { get; set; }
}

// POST /Dashboard/SaveNotificationSettings
// Categories = every category key that was on the form (hidden inputs); Enabled = the ticked ones.
// Sending both lets the server tell "switched off" apart from "missing", and notice a stale form.
public class SaveNotificationSettingsViewModel
{
    public int GroupId { get; set; }
    public List<string>? Categories { get; set; }
    public List<string>? Enabled { get; set; }
}

// Posted by details.js. Every value is re-validated on the server.
public class EditClassDetailsViewModel
{
    public int GroupId { get; set; }
    public string? Name { get; set; }
    public string? Section { get; set; }
    public string? Category { get; set; }
    public string? Description { get; set; }

    // Optional free text, owner/admin only. Informational; does not touch the Semester records.
    public string? AcademicYear { get; set; }
    public string? Semester { get; set; }
}
