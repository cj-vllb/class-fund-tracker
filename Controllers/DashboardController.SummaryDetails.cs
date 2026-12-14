using System.Globalization;
using System.Text;
using ClassFundTracker.Models;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Controllers;

// Second half of DashboardController (the class is "partial"): the Summary and Class Details pages.
// Reuses the main file's private members: _db, GetMembershipAsync, IsAdmin, IsAdminView,
// GetGroupTotalAsync, FallbackExpected, CurrentUserId and ApprovedStatus.
// [Authorize] comes from the main file.
//
// Same rule as the rest of the controller:
//   IsAdminView  decides what a page SHOWS (respects the Admin | Member switch).
//   IsAdmin      decides what a request may DO (the real role stored in the database).
public partial class DashboardController
{
    // The app shows Philippine time (UTC+8, no daylight saving). Transaction and payment
    // dates are plain dates, so only "today" needs this offset.
    private static readonly TimeSpan PhilippineOffset = TimeSpan.FromHours(8);
    private const int MaxCustomRangeDays = 1827;   // about 5 years

    private static DateOnly TodayInPh() =>
        DateOnly.FromDateTime(DateTime.UtcNow.Add(PhilippineOffset));

    // =====================================================================
    // SUMMARY  (GET /Dashboard/Summary/{groupId})
    // Every active member can open it. The numbers load through SummaryData.
    // =====================================================================
    [HttpGet]
    public async Task<IActionResult> Summary(int id)
    {
        var membership = await GetMembershipAsync(id);
        if (membership == null)
        {
            return NotFound();
        }

        return View(new SummaryPageViewModel
        {
            GroupId = id,
            GroupName = membership.Group.Name,
            OwnerName = membership.Group.Owner.FullName,
            IsAdmin = IsAdminView(membership),
            TotalFunds = await GetGroupTotalAsync(id)
        });
    }

    // GET /Dashboard/SummaryData/{groupId}?period=week|month|lastmonth|year|custom&from=&to=
    [HttpGet]
    public async Task<IActionResult> SummaryData(int id, string? period, string? from, string? to)
    {
        var membership = await GetMembershipAsync(id);
        if (membership == null)
        {
            return NotFound();
        }

        if (!TryResolvePeriod(period, from, to, out var key, out var start, out var end, out var error))
        {
            return BadRequest(new { success = false, error });
        }

        return Json(await BuildSummaryAsync(id, key, start, end));
    }

    // GET /Dashboard/SummaryExport/{groupId}?period=...  -> CSV file (opens in Excel)
    [HttpGet]
    public async Task<IActionResult> SummaryExport(int id, string? period, string? from, string? to)
    {
        var membership = await GetMembershipAsync(id);
        if (membership == null)
        {
            return NotFound();
        }

        if (!TryResolvePeriod(period, from, to, out var key, out var start, out var end, out var error))
        {
            return BadRequest(error);
        }

        var data = await BuildSummaryAsync(id, key, start, end);
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();

        sb.AppendLine("Group," + CsvText(membership.Group.Name));
        sb.AppendLine("Period," + CsvText(data.RangeLabel));
        sb.AppendLine("Generated," + CsvText(DateTime.UtcNow.Add(PhilippineOffset).ToString("MMM d, yyyy h:mm tt", inv) + " (PH time)"));
        sb.AppendLine();
        sb.AppendLine("Current Balance (as of today)," + data.CurrentBalance.ToString("0.00", inv));
        sb.AppendLine("Total Contribution (in this period)," + data.TotalContribution.ToString("0.00", inv));
        sb.AppendLine("Total Expense (in this period)," + data.TotalExpense.ToString("0.00", inv));
        sb.AppendLine("Left to Collect (as of today)," + data.LeftToCollect.ToString("0.00", inv));
        sb.AppendLine();
        sb.AppendLine((data.Granularity == "day" ? "Day" : "Month") + ",Contribution,Expense");
        for (var i = 0; i < data.Labels.Count; i++)
        {
            sb.AppendLine(CsvText(data.Labels[i]) + "," +
                          data.Contributions[i].ToString("0.00", inv) + "," +
                          data.Expenses[i].ToString("0.00", inv));
        }
        sb.AppendLine();
        sb.AppendLine("Fund Record,Total Expected,Total Expense,Collected,Left to Collect,Members Fully Paid");
        foreach (var f in data.Funds)
        {
            sb.AppendLine(CsvText(f.Name) + "," +
                          f.TotalExpected.ToString("0.00", inv) + "," +
                          f.TotalExpense.ToString("0.00", inv) + "," +
                          f.Collected.ToString("0.00", inv) + "," +
                          f.LeftToCollect.ToString("0.00", inv) + "," +
                          f.MembersFullyPaid + " out of " + f.MemberCount);
        }

        // The BOM makes Excel read the file as UTF-8.
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        var fileName = $"summary-{start:yyyy-MM-dd}-to-{end:yyyy-MM-dd}.csv";
        return File(bytes, "text/csv; charset=utf-8", fileName);
    }

    // =====================================================================
    // DETAILS  (GET /Dashboard/Details/{groupId})
    // =====================================================================
    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var membership = await GetMembershipAsync(id);
        if (membership == null)
        {
            return NotFound();
        }

        // Display rule, same as the People page: the join code and the edit controls are only
        // shown in Admin View. UpdateDetails below still checks the real role.
        var admin = IsAdminView(membership);
        var group = membership.Group;

        var semester = await _db.Semesters
            .AsNoTracking()
            .Where(s => s.GroupId == id && s.IsCurrent)
            .Select(s => new { s.Name, s.AcademicYear })
            .FirstOrDefaultAsync();

        return View(new ClassDetailsViewModel
        {
            GroupId = id,
            Name = group.Name,
            Section = group.Section,
            Category = group.Category,
            Description = group.Description,
            // A value typed on this page wins; otherwise fall back to the current Semester record.
            AcademicYear = string.IsNullOrWhiteSpace(group.AcademicYear) ? semester?.AcademicYear : group.AcademicYear,
            SemesterName = string.IsNullOrWhiteSpace(group.SemesterLabel) ? semester?.Name : group.SemesterLabel,
            ManualAcademicYear = group.AcademicYear,
            ManualSemester = group.SemesterLabel,
            OwnerName = group.Owner.FullName,
            MemberCount = await _db.GroupMembers.CountAsync(m => m.GroupId == id && m.IsActive),
            TotalFunds = await GetGroupTotalAsync(id),
            JoinCode = admin ? group.JoinCode : null,
            CanEdit = admin,
            NotificationSettings = await BuildNotificationSettingsAsync(membership)
        });
    }

    // POST /Dashboard/UpdateDetails  (fetch + JSON, Owner/Admin only)
    // The invitation code, owner, semester and member count are never read from the form.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateDetails(EditClassDetailsViewModel model)
    {
        var membership = await GetMembershipAsync(model.GroupId);
        if (membership == null)
        {
            return NotFound();
        }

        // The real role from the database, not the Admin | Member display switch.
        if (!IsAdmin(membership))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        // Tracked copy (GetMembershipAsync is read-only).
        var group = await _db.Groups.FirstOrDefaultAsync(g => g.GroupId == model.GroupId && g.DeletedAt == null);
        if (group == null)
        {
            return NotFound();
        }

        var name = (model.Name ?? string.Empty).Trim();
        var section = string.IsNullOrWhiteSpace(model.Section) ? null : model.Section.Trim();
        var category = string.IsNullOrWhiteSpace(model.Category) ? null : model.Category.Trim();
        var description = (model.Description ?? string.Empty).Trim();
        var academicYear = string.IsNullOrWhiteSpace(model.AcademicYear) ? null : model.AcademicYear.Trim();
        var semesterLabel = string.IsNullOrWhiteSpace(model.Semester) ? null : model.Semester.Trim();

        var errors = new Dictionary<string, string>();

        if (name.Length == 0) errors["Name"] = "Enter a group name.";
        else if (name.Length > 100) errors["Name"] = "Group name can be at most 100 characters.";

        if (section != null && section.Length > 50) errors["Section"] = "Section can be at most 50 characters.";

        // Never trust the dropdown. An old category that is already saved may stay as it is.
        if (category != null && category != group.Category && !GroupCategories.All.Contains(category))
        {
            errors["Category"] = "Choose one of the listed categories.";
        }

        if (academicYear != null && academicYear.Length > 20) errors["AcademicYear"] = "Academic year can be at most 20 characters.";
        if (semesterLabel != null && semesterLabel.Length > 30) errors["Semester"] = "Semester can be at most 30 characters.";

        if (description.Length > 500) errors["Description"] = "Description can be at most 500 characters.";

        if (errors.Count > 0)
        {
            return BadRequest(new { success = false, error = "Please fix the highlighted fields.", errors });
        }

        var changed = new List<string>();
        if (group.Name != name) { group.Name = name; changed.Add("name"); }
        if (group.Section != section) { group.Section = section; changed.Add("section"); }
        if (group.Category != category) { group.Category = category; changed.Add("category"); }
        if (group.Description != description) { group.Description = description; changed.Add("description"); }
        if (group.AcademicYear != academicYear) { group.AcademicYear = academicYear; changed.Add("academic year"); }
        if (group.SemesterLabel != semesterLabel) { group.SemesterLabel = semesterLabel; changed.Add("semester"); }

        if (changed.Count == 0)
        {
            return Json(new { success = true, message = "No changes to save.", name, section, category, description, academicYear, semester = semesterLabel });
        }

        _db.ActivityLogs.Add(new ActivityLog
        {
            GroupId = group.GroupId,
            UserId = CurrentUserId,
            Action = "Updated",
            EntityType = "Group",
            EntityId = group.GroupId,
            Details = "Updated the group details (" + string.Join(", ", changed) + ").",
            CreatedAt = DateTime.UtcNow
        });

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            _db.ChangeTracker.Clear();
            return BadRequest(new { success = false, error = "We couldn't save the changes. Please try again." });
        }

        return Json(new { success = true, message = "Details saved.", name, section, category, description, academicYear, semester = semesterLabel });
    }

    // =====================================================================
    // SUMMARY HELPERS
    // =====================================================================

    // Turns the chosen filter into a start and end date (both included).
    // Weeks start on Sunday.
    private static bool TryResolvePeriod(string? period, string? from, string? to,
        out string key, out DateOnly start, out DateOnly end, out string error)
    {
        var today = TodayInPh();
        error = string.Empty;
        key = "week";
        start = today;
        end = today;

        switch (period)
        {
            case "month":
                key = "month";
                start = new DateOnly(today.Year, today.Month, 1);
                end = start.AddMonths(1).AddDays(-1);
                return true;

            case "lastmonth":
                key = "lastmonth";
                start = new DateOnly(today.Year, today.Month, 1).AddMonths(-1);
                end = start.AddMonths(1).AddDays(-1);
                return true;

            case "year":
                key = "year";
                start = new DateOnly(today.Year, 1, 1);
                end = new DateOnly(today.Year, 12, 31);
                return true;

            case "custom":
                key = "custom";
                if (!DateOnly.TryParseExact(from, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out start) ||
                    !DateOnly.TryParseExact(to, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out end))
                {
                    start = today;
                    end = today;
                    error = "Choose a valid start and end date.";
                    return false;
                }

                if (end < start)
                {
                    error = "The end date can't be before the start date.";
                    return false;
                }

                if (end.DayNumber - start.DayNumber > MaxCustomRangeDays)
                {
                    error = "Choose a range of 5 years or less.";
                    return false;
                }

                return true;

            default:
                start = today.AddDays(-(int)today.DayOfWeek);
                end = start.AddDays(6);
                return true;
        }
    }

    private async Task<SummaryResultViewModel> BuildSummaryAsync(int groupId, string key, DateOnly start, DateOnly end)
    {
        var inv = CultureInfo.InvariantCulture;
        var today = TodayInPh();
        var days = end.DayNumber - start.DayNumber + 1;

        // One bar per day for short periods, one bar per month for long ones.
        var byDay = key == "week" || key == "month" || key == "lastmonth" || (key == "custom" && days <= 31);

        var result = new SummaryResultViewModel
        {
            Period = key,
            From = start.ToString("yyyy-MM-dd", inv),
            To = end.ToString("yyyy-MM-dd", inv),
            RangeLabel = start.ToString("MMM d, yyyy", inv) + " - " + end.ToString("MMM d, yyyy", inv),
            Granularity = byDay ? "day" : "month"
        };

        // ----- Money over time (FinancialTransactions: Income = contributions) -----
        var transactions = _db.FinancialTransactions.AsNoTracking().Where(t => t.GroupId == groupId);

        result.CurrentBalance = await transactions
            .Where(t => t.TransactionDate <= today)
            .SumAsync(t => t.Type == "Income" ? t.Amount : -t.Amount);

        var inPeriod = await transactions
            .Where(t => t.TransactionDate >= start && t.TransactionDate <= end)
            .Select(t => new { t.TransactionDate, t.Type, t.Amount })
            .ToListAsync();

        int BucketOf(DateOnly d) => byDay
            ? d.DayNumber - start.DayNumber
            : (d.Year - start.Year) * 12 + d.Month - start.Month;

        var buckets = byDay ? days : (end.Year - start.Year) * 12 + end.Month - start.Month + 1;
        var firstOfStartMonth = new DateOnly(start.Year, start.Month, 1);

        for (var i = 0; i < buckets; i++)
        {
            if (byDay)
            {
                var d = start.AddDays(i);
                result.Labels.Add(key == "week" ? d.ToString("dddd", inv) : d.ToString("MMM d", inv));
            }
            else
            {
                var m = firstOfStartMonth.AddMonths(i);
                result.Labels.Add(start.Year == end.Year ? m.ToString("MMM", inv) : m.ToString("MMM yy", inv));
            }

            result.Contributions.Add(0m);
            result.Expenses.Add(0m);
        }

        foreach (var t in inPeriod)
        {
            var i = BucketOf(t.TransactionDate);
            if (i < 0 || i >= buckets) continue;

            if (t.Type == "Income") result.Contributions[i] += t.Amount;
            else if (t.Type == "Expense") result.Expenses[i] += t.Amount;
        }

        result.TotalContribution = result.Contributions.Sum();
        result.TotalExpense = result.Expenses.Sum();

        // ----- Fund Record: expected / collected / left, counted up to the END of the period -----
        var memberIds = (await _db.GroupMembers
                .AsNoTracking()
                .Where(m => m.GroupId == groupId && m.IsActive)
                .Select(m => m.GroupMemberId)
                .ToListAsync())
            .ToList();

        var funds = await _db.Funds
            .AsNoTracking()
            .Where(f => f.GroupId == groupId)
            .OrderBy(f => f.Name)
            .Select(f => new { f.FundId, f.Name, f.ContributionType, f.AmountPerPeriod, f.Status })
            .ToListAsync();

        // Members selected per Subclass (a Subclass with no selection involves everybody).
        var involvedByFund = (await _db.FundMembers
                .AsNoTracking()
                .Where(fm => fm.Fund.GroupId == groupId)
                .Select(fm => new { fm.FundId, fm.GroupMemberId })
                .ToListAsync())
            .GroupBy(x => x.FundId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.GroupMemberId).ToHashSet());

        // Expenses recorded against each fund, up to the end of the period (same cut-off as Collected).
        var expenseByFund = (await transactions
                .Where(t => t.Type == "Expense" && t.FundId != null && t.TransactionDate <= end)
                .GroupBy(t => t.FundId)
                .Select(g => new { FundId = g.Key, Total = g.Sum(t => t.Amount) })
                .ToListAsync())
            .ToDictionary(x => x.FundId!.Value, x => x.Total);

        // Only APPROVED payments count as collected.
        var obligations = (await _db.Obligations
                .AsNoTracking()
                .Where(o => o.Fund.GroupId == groupId)
                .Select(o => new
                {
                    o.FundId,
                    o.GroupMemberId,
                    o.ExpectedAmount,
                    ToEnd = o.Contributions
                        .Where(c => c.Status == ApprovedStatus && c.PaymentDate <= end)
                        .Sum(c => (decimal?)c.Amount) ?? 0m,
                    ToToday = o.Contributions
                        .Where(c => c.Status == ApprovedStatus && c.PaymentDate <= today)
                        .Sum(c => (decimal?)c.Amount) ?? 0m
                })
                .ToListAsync())
            .ToLookup(o => o.FundId);

        foreach (var fund in funds)
        {
            var byMember = obligations[fund.FundId].ToDictionary(o => o.GroupMemberId);
            var fallback = FallbackExpected(fund.ContributionType, fund.AmountPerPeriod);

            // An archived Subclass (removed with its history kept) still shows what it collected and spent,
            // but it no longer collects: only members with a payment record count, and nothing is "left".
            var archived = fund.Status == ArchivedStatus;

            // Only the members involved in this Subclass (plus anyone who already has a payment record).
            var fundMemberIds = archived
                ? byMember.Keys.ToList()
                : involvedByFund.TryGetValue(fund.FundId, out var picked)
                    ? memberIds.Where(id => picked.Contains(id) || byMember.ContainsKey(id)).ToList()
                    : memberIds;

            var row = new SummaryFundRowViewModel
            {
                FundId = fund.FundId,
                Name = archived ? fund.Name + " (archived)" : fund.Name,
                MemberCount = fundMemberIds.Count,
                TotalExpense = expenseByFund.TryGetValue(fund.FundId, out var spent) ? spent : 0m,
                // Money already collected counts even if the payer has left the group.
                Collected = obligations[fund.FundId].Sum(o => o.ToEnd)
            };

            foreach (var memberId in fundMemberIds)
            {
                byMember.TryGetValue(memberId, out var ob);

                var expected = ob != null ? ob.ExpectedAmount : (fallback ?? 0m);
                var toEnd = ob?.ToEnd ?? 0m;
                var toToday = ob?.ToToday ?? 0m;

                row.TotalExpected += expected;
                if (!archived)
                {
                    row.LeftToCollect += Math.Max(0m, expected - toEnd);
                    result.LeftToCollect += Math.Max(0m, expected - toToday);
                }

                if (expected > 0m && toEnd >= expected)
                {
                    row.MembersFullyPaid++;
                }
            }

            result.Funds.Add(row);
        }

        return result;
    }

    // Spreadsheet programs run text that starts with = + - @ as a formula, so such text gets a
    // leading apostrophe. Fund and group names are typed by users.
    private static string CsvText(string value)
    {
        if (value.Length > 0 && "=+-@\t\r".IndexOf(value[0]) >= 0)
        {
            value = "'" + value;
        }

        if (value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0)
        {
            value = "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        return value;
    }
}
