using System.Data;
using ClassFundTracker.Models;
using ClassFundTracker.Services;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Controllers;

public partial class DashboardController
{
    // =====================================================================
    // DELETE SUBCLASS  (POST, Owner/Admin only). The Delete Subclass popup offers two choices:
    //
    //  mode = "archive"   Remove it from the group but KEEP its financial history. Only Fund.Status changes
    //                     (to "Archived"): it leaves the Subclass list and takes no payments, while its
    //                     contributions, obligations and ledger rows stay exactly as they are. Group totals,
    //                     the ledger and summaries are computed from those rows, so they neither lose nor
    //                     double-count anything.
    //
    //  mode = "permanent" Delete it AND every record that belongs only to it (ledger rows, contributions,
    //                     obligations, member selection) in ONE transaction, then its proof images. The group's
    //                     balance drops by whatever those ledger rows added. Needs confirmPermanent = true,
    //                     which the popup only sends after its "I understand" box is ticked.
    // =====================================================================
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteSubclass(int id, string? mode, bool confirmPermanent = false)
    {
        var fund = await _db.Funds
            .AsNoTracking()
            .Where(f => f.FundId == id)
            .Select(f => new { f.FundId, f.GroupId, f.Name, f.Status })
            .FirstOrDefaultAsync();

        if (fund == null)
        {
            return NotFound();
        }

        var membership = await GetMembershipAsync(fund.GroupId);
        if (membership == null)
        {
            return NotFound();
        }

        if (!IsAdmin(membership))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        return mode switch
        {
            "archive" => await ArchiveSubclassAsync(membership, fund.FundId, fund.Name, fund.Status),
            "permanent" => await DeleteSubclassPermanentlyAsync(membership, fund.FundId, fund.Name, confirmPermanent),
            _ => BadRequest()
        };
    }

    // ----- Choice A: remove from the group, keep the financial history -----
    private async Task<IActionResult> ArchiveSubclassAsync(GroupMember membership, int fundId, string name, string status)
    {
        var back = RedirectToAction(nameof(Subclass), new { id = fundId });

        if (status == ArchivedStatus)
        {
            TempData["Error"] = $"\"{name}\" is already archived.";
            return back;
        }

        // The Subclass row lock (LockFundAndGetStatusAsync) is taken FIRST and is what keeps payments out:
        // AddContribution takes the same lock before it inserts a payment, so the count below either already
        // includes that payment or the payment waits until this transaction ends and then sees "Archived".
        // That makes Serializable (range locks on the Contributions table) unnecessary here.
        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            var current = await LockFundAndGetStatusAsync(fundId, membership.GroupId);
            if (current == null || current == ArchivedStatus)
            {
                await SafeRollbackAsync(transaction);
                TempData["Error"] = current == null
                    ? "That subclass no longer exists. Nothing was archived."
                    : $"\"{name}\" is already archived.";
                return current == null ? RedirectToAction(nameof(Index), new { id = membership.GroupId }) : back;
            }

            // A waiting payment would be stuck: an archived Subclass is read-only.
            var waiting = await _db.Contributions
                .CountAsync(c => c.Obligation.FundId == fundId && c.Status == WaitingStatus);

            if (waiting > 0)
            {
                await SafeRollbackAsync(transaction);
                TempData["Error"] = $"{waiting} {(waiting == 1 ? "payment is" : "payments are")} waiting for approval in \"{name}\". " +
                                    "Approve or reject them first, so the history you keep is complete.";
                return back;
            }

            var changed = await _db.Funds
                .Where(f => f.FundId == fundId && f.GroupId == membership.GroupId && f.Status != ArchivedStatus)
                .ExecuteUpdateAsync(s => s.SetProperty(f => f.Status, ArchivedStatus));

            if (changed == 0)
            {
                await SafeRollbackAsync(transaction);
                TempData["Error"] = $"\"{name}\" was changed by someone else. Nothing was archived.";
                return back;
            }

            _db.ActivityLogs.Add(new ActivityLog
            {
                GroupId = membership.GroupId,
                UserId = CurrentUserId,
                Action = "Archived",
                EntityType = "Fund",
                EntityId = fundId,
                Details = Truncate($"Archived the subclass \"{name}\". Its payments and ledger entries were kept.", 500),
                CreatedAt = DateTime.UtcNow
            });

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (Exception ex) when (IsDatabaseFailure(ex))
        {
            await SafeRollbackAsync(transaction);
            _db.ChangeTracker.Clear();
            _log.LogError(ex, "Archiving subclass {FundId} failed and was rolled back.", fundId);
            TempData["Error"] = "We couldn't archive the subclass, so nothing was changed. Please try again.";
            return back;
        }

        TempData["Success"] = $"\"{name}\" was removed from the subclass list. Its payments and ledger entries were kept.";
        return RedirectToAction(nameof(Index), new { id = membership.GroupId });
    }

    // ----- Choice B: delete the Subclass and all of its records -----
    private async Task<IActionResult> DeleteSubclassPermanentlyAsync(GroupMember membership, int fundId, string name, bool confirmed)
    {
        var back = RedirectToAction(nameof(Subclass), new { id = fundId });

        // The explicit confirmation is required by the server too, not only by the popup.
        if (!confirmed)
        {
            TempData["Error"] = "Confirm that you understand the records will be deleted permanently.";
            return back;
        }

        var groupId = membership.GroupId;
        List<string> proofFiles;
        int contributions, transactions;

        // All foreign keys are Restrict, so the rows are deleted deepest first. If anything outside this
        // Subclass still pointed at one of them, the delete fails and the whole transaction rolls back.
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            // Subclass row lock first, like archiving and payments: a payment being submitted or approved right
            // now either commits before this starts (and is deleted with the rest) or waits and then finds the
            // Subclass gone. Taking it first also keeps the lock order the same everywhere (no deadlocks).
            if (await LockFundAndGetStatusAsync(fundId, groupId) == null)
            {
                await SafeRollbackAsync(transaction);
                TempData["Error"] = "That subclass no longer exists. Nothing was deleted.";
                return RedirectToAction(nameof(Index), new { id = groupId });
            }

            proofFiles = await _db.Contributions
                .Where(c => c.Obligation.FundId == fundId && c.ProofImagePath != null && c.ProofImagePath != "")
                .Select(c => c.ProofImagePath!)
                .ToListAsync();

            // 1. Ledger rows of this Subclass (they reference its contributions).
            transactions = await SubclassTransactions(groupId, fundId).ExecuteDeleteAsync();

            // 2. Payments, 3. what each member owed, 4. the member selection.
            contributions = await _db.Contributions.Where(c => c.Obligation.FundId == fundId).ExecuteDeleteAsync();
            await _db.Obligations.Where(o => o.FundId == fundId).ExecuteDeleteAsync();
            await _db.FundMembers.Where(fm => fm.FundId == fundId).ExecuteDeleteAsync();

            // 5. The Subclass itself, only inside the verified group.
            var removed = await _db.Funds
                .Where(f => f.FundId == fundId && f.GroupId == groupId)
                .ExecuteDeleteAsync();

            if (removed != 1)
            {
                await SafeRollbackAsync(transaction);
                TempData["Error"] = "That subclass no longer exists. Nothing was deleted.";
                return RedirectToAction(nameof(Index), new { id = groupId });
            }

            // The group's own history keeps a line about it (activity logs reference the group, not the Subclass).
            _db.ActivityLogs.Add(new ActivityLog
            {
                GroupId = groupId,
                UserId = CurrentUserId,
                Action = "Deleted",
                EntityType = "Fund",
                EntityId = fundId,
                Details = Truncate($"Permanently deleted the subclass \"{name}\" with {contributions} payment(s) and {transactions} ledger entr{(transactions == 1 ? "y" : "ies")}.", 500),
                CreatedAt = DateTime.UtcNow
            });

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (Exception ex) when (IsDatabaseFailure(ex))
        {
            await SafeRollbackAsync(transaction);
            _db.ChangeTracker.Clear();
            _log.LogError(ex, "Permanent deletion of subclass {FundId} failed and was rolled back.", fundId);
            TempData["Error"] = "We couldn't delete the subclass, so nothing was removed. Please try again.";
            return back;
        }

        // Files only after the commit: if the database part had failed, the proofs would still be needed.
        GroupPurge.DeleteProofFiles(_env.ContentRootPath, proofFiles, _log);

        TempData["Success"] = $"\"{name}\" and all of its records were deleted permanently.";
        return RedirectToAction(nameof(Index), new { id = groupId });
    }

    // =====================================================================
    // RESTORE AN ARCHIVED SUBCLASS  (POST, Owner/Admin only)
    // Only Fund.Status changes (Archived -> Active). Payments, obligations and ledger rows were never touched by
    // archiving, so they are simply counted again where active Subclasses are counted: nothing is copied or
    // recalculated, and the group balance (sum of ledger rows) is the same before and after.
    // The status it had before archiving is not stored, so it comes back as Active; an admin can still set it
    // to Closed with Edit Subclass.
    // =====================================================================
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RestoreSubclass(int id, string? returnUrl)
    {
        var fund = await _db.Funds
            .AsNoTracking()
            .Where(f => f.FundId == id)
            .Select(f => new { f.FundId, f.GroupId, f.Name, f.Status })
            .FirstOrDefaultAsync();

        if (fund == null)
        {
            return NotFound();
        }

        var membership = await GetMembershipAsync(fund.GroupId);
        if (membership == null)
        {
            return NotFound();
        }

        if (!IsAdmin(membership))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        IActionResult Back() => !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Subclass), new { id = fund.FundId });

        if (fund.Status != ArchivedStatus)
        {
            TempData["Error"] = $"\"{fund.Name}\" isn't archived.";
            return Back();
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            // Conditional, so two admins restoring at once change (and log) it only once.
            var changed = await _db.Funds
                .Where(f => f.FundId == fund.FundId && f.GroupId == membership.GroupId && f.Status == ArchivedStatus)
                .ExecuteUpdateAsync(s => s.SetProperty(f => f.Status, "Active"));

            if (changed == 0)
            {
                await SafeRollbackAsync(transaction);
                TempData["Error"] = $"\"{fund.Name}\" was changed by someone else. Nothing was restored.";
                return Back();
            }

            _db.ActivityLogs.Add(new ActivityLog
            {
                GroupId = membership.GroupId,
                UserId = CurrentUserId,
                Action = "Restored",
                EntityType = "Fund",
                EntityId = fund.FundId,
                Details = Truncate($"Restored the archived subclass \"{fund.Name}\" to the subclass list.", 500),
                CreatedAt = DateTime.UtcNow
            });

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (Exception ex) when (IsDatabaseFailure(ex))
        {
            await SafeRollbackAsync(transaction);
            _db.ChangeTracker.Clear();
            _log.LogError(ex, "Restoring subclass {FundId} failed and was rolled back.", fund.FundId);
            TempData["Error"] = "We couldn't restore the subclass, so nothing was changed. Please try again.";
            return Back();
        }

        TempData["Success"] = $"\"{fund.Name}\" was restored to the subclass list with its payment history.";
        return Back();
    }

    // The Admin dashboard's "Archived Subclasses" list, with figures computed from the records that still exist.
    private async Task<List<ArchivedSubclassViewModel>> BuildArchivedSubclassesAsync(int groupId)
    {
        var archived = await _db.Funds
            .AsNoTracking()
            .Where(f => f.GroupId == groupId && f.Status == ArchivedStatus)
            .OrderBy(f => f.Name)
            .Select(f => new ArchivedSubclassViewModel { FundId = f.FundId, Name = f.Name })
            .ToListAsync();

        if (archived.Count == 0)
        {
            return archived;
        }

        var ids = archived.Select(a => a.FundId).ToList();

        var payments = await _db.Contributions
            .AsNoTracking()
            .Where(c => ids.Contains(c.Obligation.FundId))
            .GroupBy(c => c.Obligation.FundId)
            .Select(g => new
            {
                FundId = g.Key,
                Count = g.Count(),
                Collected = g.Where(c => c.Status == ApprovedStatus).Sum(c => (decimal?)c.Amount) ?? 0m
            })
            .ToDictionaryAsync(x => x.FundId);

        // Same rows SubclassTransactions() selects (and "Delete permanently" removes), for all archived ones at once.
        var ledger = await _db.FinancialTransactions
            .AsNoTracking()
            .Where(t => t.GroupId == groupId
                && ((t.FundId != null && ids.Contains(t.FundId.Value))
                    || (t.ContributionId != null && ids.Contains(t.Contribution!.Obligation.FundId))))
            .Select(t => new
            {
                t.FundId,
                ContributionFundId = t.ContributionId != null ? (int?)t.Contribution!.Obligation.FundId : null,
                t.Type,
                t.Amount
            })
            .ToListAsync();

        var archivedAt = await _db.ActivityLogs
            .AsNoTracking()
            .Where(l => l.GroupId == groupId && l.EntityType == "Fund" && l.Action == "Archived"
                && l.EntityId != null && ids.Contains(l.EntityId.Value))
            .GroupBy(l => l.EntityId)
            .Select(g => new { FundId = g.Key, At = g.Max(l => l.CreatedAt) })
            .ToListAsync();

        foreach (var row in archived)
        {
            if (payments.TryGetValue(row.FundId, out var p))
            {
                row.PaymentCount = p.Count;
                row.Collected = p.Collected;
            }

            row.LedgerEntryCount = ledger.Count(t => t.FundId == row.FundId || t.ContributionFundId == row.FundId);
            // Like an active Subclass card: income minus expenses recorded against it.
            row.TotalFunds = ledger.Where(t => t.FundId == row.FundId)
                .Sum(t => t.Type == "Income" ? t.Amount : -t.Amount);
            row.ArchivedAt = archivedAt.FirstOrDefault(a => a.FundId == row.FundId)?.At;
        }

        return archived;
    }

    // Locks ONE Subclass row until the current transaction ends and returns its current values (null = not in this
    // group). The UPDATE changes nothing (Status = Status), but SQL Server still takes an exclusive row lock, held
    // until commit or rollback, whatever the isolation level (also with READ_COMMITTED_SNAPSHOT, Azure SQL's default).
    //
    // LOCK ORDER RULE: everything that changes a Subclass or the money in it takes this lock as its FIRST database
    // statement inside its transaction: submitting, approving and recording payments, Mark Paid, editing,
    // archiving and permanent deletion. So for one Subclass they run strictly one after another, always taking the
    // same first lock (no deadlocks between them), and every check made after it (status, balances, obligations)
    // reads the latest committed data. Other Subclasses and groups are never blocked. Call inside a transaction.
    private async Task<LockedFund?> LockFundAsync(int fundId, int groupId)
    {
        var locked = await _db.Funds
            .Where(f => f.FundId == fundId && f.GroupId == groupId)
            .ExecuteUpdateAsync(s => s.SetProperty(f => f.Status, f => f.Status));

        if (locked == 0)
        {
            return null;
        }

        return await _db.Funds
            .AsNoTracking()
            .Where(f => f.FundId == fundId)
            .Select(f => new LockedFund(f.Status, f.Name, f.ContributionType, f.AmountPerPeriod))
            .FirstOrDefaultAsync();
    }

    private async Task<string?> LockFundAndGetStatusAsync(int fundId, int groupId) =>
        (await LockFundAsync(fundId, groupId))?.Status;

    // The Subclass as it is right now, read under its row lock.
    private sealed record LockedFund(string Status, string Name, string ContributionType, decimal? AmountPerPeriod);

    // One member's obligation for one Subclass, read fresh from the database (not from the change tracker), so it
    // includes payments committed by other requests. Approved and waiting amounts are kept apart: only Approved
    // payments are collected money. Null = the member has no obligation row yet (none is created before a payment).
    private Task<ObligationState?> ReadObligationStateAsync(int fundId, int groupMemberId) =>
        _db.Obligations
            .AsNoTracking()
            .Where(o => o.FundId == fundId && o.GroupMemberId == groupMemberId)
            .Select(o => new ObligationState(
                o.ObligationId,
                o.ExpectedAmount,
                o.Contributions.Where(c => c.Status == ApprovedStatus).Sum(c => (decimal?)c.Amount) ?? 0m,
                o.Contributions.Where(c => c.Status == WaitingStatus).Sum(c => (decimal?)c.Amount) ?? 0m))
            .FirstOrDefaultAsync();

    private sealed record ObligationState(int ObligationId, decimal ExpectedAmount, decimal Approved, decimal Waiting);

    // A database failure, in any of the three shapes it reaches us: EF Core's DbUpdateException, the driver's
    // DbException, or EF Core's "transient failure" InvalidOperationException wrapping a DbException. EF Core uses
    // that last one for errors it classes as transient, which include a DEADLOCK VICTIM (error 1205) and a dropped
    // or killed connection, so without it those would escape the catch blocks as an error page.
    private static bool IsDatabaseFailure(Exception ex) =>
        ex is DbUpdateException or System.Data.Common.DbException
        || (ex is InvalidOperationException && ex.InnerException is DbUpdateException or System.Data.Common.DbException);

    // Rolls back a transaction without letting a failed rollback hide the real problem. When SQL Server ends a
    // transaction itself (a deadlock victim, a broken connection, XACT_ABORT), it has already rolled it back and a
    // second rollback throws "This SqlTransaction has completed". That is logged here as a warning; the caller still
    // logs the ORIGINAL exception and shows its own message.
    private async Task SafeRollbackAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Data.Common.DbException)
        {
            _log.LogWarning(ex, "The database had already ended the transaction, so it could not be rolled back again.");
        }
    }

    private static string ClosedForPaymentsMessage(string status, string what = "contributions") => status == ArchivedStatus
        ? $"This subclass is archived, so it can't take new {what}."
        : $"This subclass is closed, so it can't take new {what}.";

    // Removes a proof file written for a payment that was not saved. Best effort: the file is unreferenced anyway.
    private void DeleteFileQuietly(string? fullPath)
    {
        if (fullPath == null)
        {
            return;
        }

        try
        {
            if (System.IO.File.Exists(fullPath))
            {
                System.IO.File.Delete(fullPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "Could not remove an unsaved proof file.");
        }
    }

    // Ledger rows that belong to one Subclass: recorded against it, or created by approving one of its payments.
    // Always limited to the verified group.
    private IQueryable<FinancialTransaction> SubclassTransactions(int groupId, int fundId) =>
        _db.FinancialTransactions.Where(t => t.GroupId == groupId
            && (t.FundId == fundId || (t.ContributionId != null && t.Contribution!.Obligation.FundId == fundId)));

    // Titles stay unique per group, archived Subclasses included (the ledger shows Subclasses by title).
    private async Task<string> DuplicateNameMessageAsync(int groupId, string name, int? exceptFundId)
    {
        var activeClash = await _db.Funds.AnyAsync(f => f.GroupId == groupId && f.Name == name
            && f.Status != ArchivedStatus && (exceptFundId == null || f.FundId != exceptFundId));

        return activeClash
            ? "This group already has a subclass with that title."
            : "An archived subclass already uses that title (its history is kept). Choose another title.";
    }
}
