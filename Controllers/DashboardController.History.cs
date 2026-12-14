using System.Globalization;
using ClassFundTracker.Models;
using ClassFundTracker.Services;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Controllers;

// Third part of DashboardController (Transaction History: the ledger of ONE group).
// Reuses: _db, _env, ProofFileName, GetMembershipAsync, IsAdmin, IsAdminView, GetGroupTotalAsync,
// Truncate, CurrentUserId, TodayInPh and TryResolvePeriod (SummaryDetails.cs).
//   IsAdminView  decides what the page SHOWS (respects the Admin | Member switch).
//   IsAdmin      decides what a request may DO (the real role stored in the database).
public partial class DashboardController
{
    private const int HistoryPageSize = 15;
    private const decimal MaxTransactionAmount = 99999999.99m;
    private static readonly string[] HistoryPeriods = { "week", "month", "lastmonth", "year", "custom" };

    // =====================================================================
    // TRANSACTION HISTORY  (GET /Dashboard/MyHistory/{groupId})
    // Every active member can read the group ledger. Only Owner/Admin can add entries.
    // =====================================================================
    [HttpGet]
    public async Task<IActionResult> MyHistory(int id)
    {
        var membership = await GetMembershipAsync(id);
        if (membership == null)
        {
            return NotFound();
        }

        var admin = IsAdminView(membership);
        var inv = CultureInfo.InvariantCulture;

        var funds = await _db.Funds
            .AsNoTracking()
            .Where(f => f.GroupId == id)
            .OrderBy(f => f.Name)
            .Select(f => new { f.FundId, f.Name, f.Status })
            .ToListAsync();

        var model = new HistoryPageViewModel
        {
            GroupId = id,
            GroupName = membership.Group.Name,
            OwnerName = membership.Group.Owner.FullName,
            IsAdmin = admin,
            TotalFunds = await GetGroupTotalAsync(id),
            TodayIso = TodayInPh().ToString("yyyy-MM-dd", inv),
            Subclasses = funds
                .Select(f => new HistoryOptionViewModel
                {
                    Value = f.FundId.ToString(inv),
                    // Archived Subclasses keep their ledger rows, so they stay in the filter, marked as such.
                    Label = f.Status == ArchivedStatus ? f.Name + " (archived)" : f.Name
                })
                .ToList()
        };

        if (admin)
        {
            model.ActiveSubclasses = funds
                .Where(f => f.Status == "Active")
                .Select(f => new HistoryOptionViewModel { Value = f.FundId.ToString(inv), Label = f.Name })
                .ToList();

            var members = await _db.GroupMembers
                .AsNoTracking()
                .Where(m => m.GroupId == id && m.IsActive)
                .Select(m => new { m.GroupMemberId, m.User.FullName })
                .ToListAsync();

            model.Members = members
                .OrderBy(m => m.FullName, StringComparer.CurrentCultureIgnoreCase)
                .Select(m => new HistoryOptionViewModel { Value = m.GroupMemberId.ToString(inv), Label = m.FullName })
                .ToList();
        }

        return View(model);
    }

    // GET /Dashboard/MyHistoryData/{groupId}?q=&type=&fund=&period=&from=&to=&page=
    [HttpGet]
    public async Task<IActionResult> MyHistoryData(int id, string? q, string? type, string? fund,
        string? period, string? from, string? to, int page = 1)
    {
        var membership = await GetMembershipAsync(id);
        if (membership == null)
        {
            return NotFound();
        }

        var query = _db.FinancialTransactions.AsNoTracking().Where(t => t.GroupId == id);

        if (type == "Income" || type == "Expense")
        {
            query = query.Where(t => t.Type == type);
        }

        if (fund == "none")
        {
            query = query.Where(t => t.FundId == null);
        }
        else if (int.TryParse(fund, NumberStyles.None, CultureInfo.InvariantCulture, out var fundId))
        {
            query = query.Where(t => t.FundId == fundId);
        }

        if (period != null && HistoryPeriods.Contains(period))
        {
            if (!TryResolvePeriod(period, from, to, out _, out var start, out var end, out var error))
            {
                return BadRequest(new { success = false, error });
            }

            query = query.Where(t => t.TransactionDate >= start && t.TransactionDate <= end);
        }

        var term = (q ?? string.Empty).Trim();
        if (term.Length > 100) term = term.Substring(0, 100);
        if (term.Length > 0)
        {
            query = query.Where(t =>
                t.Description.Contains(term) ||
                (t.Fund != null && t.Fund.Name.Contains(term)) ||
                (t.PaidBy != null && t.PaidBy.FullName.Contains(term)) ||
                (t.PaidByName != null && t.PaidByName.Contains(term)) ||
                (t.Contribution != null && t.Contribution.Obligation.GroupMember.User.FullName.Contains(term)) ||
                t.RecordedBy.FullName.Contains(term));
        }

        var totalCount = await query.CountAsync();
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)HistoryPageSize));
        page = Math.Min(Math.Max(1, page), totalPages);

        // Name: a chosen member, else a typed outside name, else the member the contribution is for
        // (an admin may have recorded it for them), else (old rows) the person who recorded it.
        var rows = await query
            .OrderByDescending(t => t.TransactionDate)
            .ThenByDescending(t => t.TransactionId)
            .Skip((page - 1) * HistoryPageSize)
            .Take(HistoryPageSize)
            .Select(t => new
            {
                t.TransactionId,
                t.TransactionDate,
                t.Type,
                t.Amount,
                Subclass = t.Fund != null ? t.Fund.Name : null,
                Name = t.PaidBy != null
                    ? t.PaidBy.FullName
                    : (t.PaidByName ?? (t.Contribution != null
                        ? t.Contribution.Obligation.GroupMember.User.FullName
                        : t.RecordedBy.FullName))
            })
            .ToListAsync();

        return Json(new HistoryResultViewModel
        {
            Page = page,
            PageSize = HistoryPageSize,
            TotalCount = totalCount,
            TotalPages = totalPages,
            Rows = rows.Select(r => new HistoryRowViewModel
            {
                Id = r.TransactionId,
                Date = r.TransactionDate.ToString("MMM d, yyyy", CultureInfo.InvariantCulture),
                Name = r.Name,
                Subclass = r.Subclass,
                Type = r.Type,
                Amount = r.Amount
            }).ToList()
        });
    }

    // GET /Dashboard/MyHistoryDetail/{groupId}?txId=
    // What an admin sees follows the Admin | Member switch (IsAdminView), so Member View is a true preview.
    [HttpGet]
    public async Task<IActionResult> MyHistoryDetail(int id, int txId)
    {
        var membership = await GetMembershipAsync(id);
        if (membership == null)
        {
            return NotFound();
        }

        var admin = IsAdminView(membership);
        var userId = CurrentUserId;

        var t = await _db.FinancialTransactions
            .AsNoTracking()
            .Where(x => x.TransactionId == txId && x.GroupId == id)
            .Select(x => new
            {
                x.TransactionId,
                x.Type,
                x.Amount,
                x.TransactionDate,
                x.Description,
                x.CreatedAt,
                Subclass = x.Fund != null ? x.Fund.Name : null,
                Name = x.PaidBy != null
                    ? x.PaidBy.FullName
                    : (x.PaidByName ?? (x.Contribution != null
                        ? x.Contribution.Obligation.GroupMember.User.FullName
                        : x.RecordedBy.FullName)),
                RecordedBy = x.RecordedBy.FullName,
                FromContribution = x.ContributionId != null,
                Remarks = x.Contribution != null ? x.Contribution.Remarks : null,
                ProofPath = x.Contribution != null ? x.Contribution.ProofImagePath : null,
                SubmittedById = x.Contribution != null ? x.Contribution.SubmittedById : null
            })
            .FirstOrDefaultAsync();

        if (t == null)
        {
            return NotFound();
        }

        // Same rule as ProofImage: payment proofs and notes are private to the group's admins and the
        // person who submitted the payment. Everyone else gets the transaction without them.
        var mayOpenProof = admin || t.SubmittedById == userId;

        return Json(new
        {
            type = t.Type,
            amount = t.Amount,
            date = t.TransactionDate.ToString("MMM d, yyyy", CultureInfo.InvariantCulture),
            description = t.Description,
            subclass = t.Subclass,
            name = t.Name,
            recordedBy = t.RecordedBy,
            recordedAt = t.CreatedAt.ToString("o", CultureInfo.InvariantCulture),
            source = t.FromContribution ? "Approved Subclass payment" : "Recorded manually",
            remarks = mayOpenProof ? t.Remarks : null,
            proofUrl = mayOpenProof && !string.IsNullOrEmpty(t.ProofPath)
                ? Url.Action(nameof(HistoryProof), "Dashboard", new { id, txId })
                : null
        });
    }

    // GET /Dashboard/HistoryProof/{groupId}?txId=
    // Proofs live in App_Data/proofs (outside wwwroot) and are served only after the same check
    // as ProofImage: a real Owner/Admin of the group, or the member who submitted the payment.
    [HttpGet]
    public async Task<IActionResult> HistoryProof(int id, int txId)
    {
        var membership = await GetMembershipAsync(id);
        if (membership == null)
        {
            return NotFound();
        }

        var proof = await _db.FinancialTransactions
            .AsNoTracking()
            .Where(x => x.TransactionId == txId && x.GroupId == id && x.Contribution != null)
            .Select(x => new { x.Contribution!.ProofImagePath, x.Contribution.SubmittedById })
            .FirstOrDefaultAsync();

        if (proof == null || string.IsNullOrEmpty(proof.ProofImagePath))
        {
            return NotFound();
        }

        if (!IsAdmin(membership) && proof.SubmittedById != CurrentUserId)
        {
            // Same 404 as "no such proof", so nobody can probe for other people's files.
            return NotFound();
        }

        var fileName = Path.GetFileName(proof.ProofImagePath);
        if (!ProofFileName.IsMatch(fileName))
        {
            return NotFound();
        }

        var fullPath = Path.Combine(_env.ContentRootPath, "App_Data", "proofs", fileName);
        if (!System.IO.File.Exists(fullPath))
        {
            return NotFound();
        }

        var contentType = Path.GetExtension(fileName) switch
        {
            ".png" => "image/png",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            _ => "image/jpeg"
        };

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Cache-Control"] = "private, max-age=3600";
        return PhysicalFile(fullPath, contentType);
    }

    // =====================================================================
    // ADD INCOME / ADD EXPENSE  (POST, fetch + JSON, Owner/Admin only)
    // For money that is NOT a member's Subclass payment (donations, purchases...). Member payments
    // go through Contributions, which create their own Income row, so nothing is entered twice.
    // Entries are never edited or deleted: a mistake is fixed with an opposite entry.
    // =====================================================================
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddTransaction(AddTransactionViewModel model)
    {
        var membership = await GetMembershipAsync(model.GroupId);
        if (membership == null)
        {
            return NotFound();
        }

        if (!IsAdmin(membership))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        if (model.Type != "Income" && model.Type != "Expense")
        {
            return BadRequest(new { success = false, error = "Choose income or expense." });
        }

        var inv = CultureInfo.InvariantCulture;
        var errors = new Dictionary<string, string>();

        // ----- Amount -----
        decimal amount = 0m;
        var amountText = (model.Amount ?? string.Empty).Trim();
        if (amountText.Length == 0)
        {
            errors["Amount"] = "Enter the amount.";
        }
        else if (!MoneyInput.TryParse(amountText, out amount) || amount <= 0m)
        {
            errors["Amount"] = "Enter a valid amount greater than zero, e.g. 1,000 or 1,000.50.";
        }
        else if (decimal.Round(amount, 2) != amount)
        {
            errors["Amount"] = "Use at most two decimal places.";
        }
        else if (amount > MaxTransactionAmount)
        {
            errors["Amount"] = "That amount is too large.";
        }

        // ----- Name (person who paid): a member of THIS group, or an outside name -----
        string? paidById = null;
        string? paidByName = null;
        var payer = (model.Payer ?? string.Empty).Trim();

        if (payer == "other")
        {
            var typed = (model.PaidByName ?? string.Empty).Trim();
            if (typed.Length == 0) errors["PaidByName"] = "Type the name of the person who paid.";
            else if (typed.Length > 100) errors["PaidByName"] = "The name can be at most 100 characters.";
            else paidByName = typed;
        }
        else if (int.TryParse(payer, NumberStyles.None, inv, out var memberId))
        {
            paidById = await _db.GroupMembers
                .AsNoTracking()
                .Where(m => m.GroupMemberId == memberId && m.GroupId == model.GroupId && m.IsActive)
                .Select(m => m.UserId)
                .FirstOrDefaultAsync();

            if (paidById == null) errors["Payer"] = "Choose a member from the list.";
        }
        else
        {
            errors["Payer"] = "Choose who paid.";
        }

        // ----- Description -----
        var description = (model.Description ?? string.Empty).Trim();
        if (description.Length == 0) errors["Description"] = "Enter a description.";
        else if (description.Length > 200) errors["Description"] = "Description can be at most 200 characters.";

        // ----- Date -----
        var date = default(DateOnly);
        var dateText = (model.Date ?? string.Empty).Trim();
        if (dateText.Length == 0)
        {
            errors["Date"] = "Choose a date.";
        }
        else if (!DateOnly.TryParseExact(dateText, "yyyy-MM-dd", inv, DateTimeStyles.None, out date) || date.Year < 2000)
        {
            errors["Date"] = "Choose a valid date.";
        }
        else if (date > TodayInPh())
        {
            errors["Date"] = "The date can't be in the future.";
        }

        // ----- Subclass (optional): an ACTIVE Subclass of THIS group -----
        int? fundId = null;
        if (!string.IsNullOrWhiteSpace(model.FundId))
        {
            if (!int.TryParse(model.FundId.Trim(), NumberStyles.None, inv, out var parsedFund) ||
                !await _db.Funds.AnyAsync(f => f.FundId == parsedFund && f.GroupId == model.GroupId && f.Status == "Active"))
            {
                errors["FundId"] = "Choose an active Subclass from the list.";
            }
            else
            {
                fundId = parsedFund;
            }
        }

        if (errors.Count > 0)
        {
            return BadRequest(new { success = false, error = "Please fix the highlighted fields.", errors });
        }

        var now = DateTime.UtcNow;
        var isIncome = model.Type == "Income";

        var entry = new FinancialTransaction
        {
            GroupId = model.GroupId,
            FundId = fundId,
            Type = model.Type!,
            Amount = amount,
            Description = description,
            TransactionDate = date,
            RecordedById = CurrentUserId,
            PaidById = paidById,
            PaidByName = paidByName,
            CreatedAt = now
        };

        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            _db.FinancialTransactions.Add(entry);
            await _db.SaveChangesAsync();   // gives the entry its id

            var details = $"Recorded {(isIncome ? "an income" : "an expense")} of {DashboardFormat.Money(amount)}: {description}";
            _db.ActivityLogs.Add(new ActivityLog
            {
                GroupId = model.GroupId,
                UserId = CurrentUserId,
                Action = "Recorded",
                EntityType = "Transaction",
                EntityId = entry.TransactionId,
                Details = Truncate(details, 500),
                CreatedAt = now
            });
            await _db.SaveChangesAsync();

            await transaction.CommitAsync();
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync();
            _db.ChangeTracker.Clear();
            return BadRequest(new { success = false, error = "We couldn't save the entry. Please try again." });
        }

        var total = await GetGroupTotalAsync(model.GroupId);
        return Json(new
        {
            success = true,
            message = $"{(isIncome ? "Income" : "Expense")} of {DashboardFormat.Money(amount)} was recorded.",
            balance = total,
            totalFundsLabel = DashboardFormat.Money(total)   // same text as the banner
        });
    }
}
