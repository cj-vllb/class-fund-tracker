using System.Text.RegularExpressions;
using ClassFundTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Services;

// Permanent deletion of ONE group that is in Trash, together with every record that belongs only to it:
// ledger transactions, contributions, obligations, fund memberships, funds (Subclasses), semesters,
// notifications, notification settings, activity logs and memberships. User accounts are never touched.
//
// All foreign keys are Restrict (no cascade), so the children are deleted explicitly, deepest first,
// inside ONE database transaction: either everything is removed or nothing is.
//
// Every delete is scoped by the group's id. If some row of ANOTHER group still pointed at one of these
// rows (which the app never creates), the Restrict foreign key makes the delete fail and the whole
// transaction rolls back, so other groups are never changed.
public static class GroupPurge
{
    // Same format AddContribution uses for proof files; anything else is never deleted from disk.
    private static readonly Regex ProofFileName =
        new Regex("^[0-9a-f]{32}\\.(jpg|png|gif|webp)$", RegexOptions.Compiled);

    public sealed record Result(int Transactions, int Contributions, int Funds, IReadOnlyList<string> ProofFiles);

    // Returns null (and deletes nothing) when the group does not exist or is no longer in Trash,
    // e.g. it was restored a moment ago. Database errors are thrown; the transaction is then rolled back.
    public static async Task<Result?> DeleteGroupAndRecordsAsync(ApplicationDbContext db, int groupId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        if (!await db.Groups.AnyAsync(g => g.GroupId == groupId && g.DeletedAt != null, ct))
        {
            await tx.RollbackAsync(ct);
            return null;
        }

        // Proof files are on disk, not in the database: remember them so they can be removed after the commit.
        var proofFiles = await db.Contributions
            .Where(c => c.Obligation.Fund.GroupId == groupId && c.ProofImagePath != null && c.ProofImagePath != "")
            .Select(c => c.ProofImagePath!)
            .ToListAsync(ct);

        // 1. Ledger rows (they reference contributions and funds).
        var transactions = await db.FinancialTransactions
            .Where(t => t.GroupId == groupId)
            .ExecuteDeleteAsync(ct);

        // 2. Payments (they reference obligations).
        var contributions = await db.Contributions
            .Where(c => c.Obligation.Fund.GroupId == groupId)
            .ExecuteDeleteAsync(ct);

        // 3. What each member owes per fund (references funds and memberships).
        await db.Obligations
            .Where(o => o.Fund.GroupId == groupId)
            .ExecuteDeleteAsync(ct);

        // 4. Which members are involved in each fund.
        await db.FundMembers
            .Where(fm => fm.Fund.GroupId == groupId)
            .ExecuteDeleteAsync(ct);

        // 5. The funds (Subclasses), then the semesters they may point to.
        var funds = await db.Funds
            .Where(f => f.GroupId == groupId)
            .ExecuteDeleteAsync(ct);

        await db.Semesters
            .Where(s => s.GroupId == groupId)
            .ExecuteDeleteAsync(ct);

        // 6. Everything else that hangs off the group.
        await db.Notifications.Where(n => n.GroupId == groupId).ExecuteDeleteAsync(ct);
        await db.NotificationPreferences.Where(p => p.GroupMember.GroupId == groupId).ExecuteDeleteAsync(ct);
        await db.ActivityLogs.Where(l => l.GroupId == groupId).ExecuteDeleteAsync(ct);
        await db.GroupMembers.Where(m => m.GroupId == groupId).ExecuteDeleteAsync(ct);

        // 7. The group itself, only if it is STILL in Trash. If it was restored while we were deleting,
        //    nothing is committed.
        var groups = await db.Groups
            .Where(g => g.GroupId == groupId && g.DeletedAt != null)
            .ExecuteDeleteAsync(ct);

        if (groups != 1)
        {
            await tx.RollbackAsync(ct);
            return null;
        }

        await tx.CommitAsync(ct);
        return new Result(transactions, contributions, funds, proofFiles);
    }

    // Best effort, after the commit: a file that can't be removed only wastes disk space,
    // it is no longer reachable because its database row is gone.
    public static void DeleteProofFiles(string contentRootPath, IEnumerable<string> storedPaths, ILogger log)
    {
        var folder = Path.Combine(contentRootPath, "App_Data", "proofs");

        foreach (var stored in storedPaths)
        {
            var fileName = Path.GetFileName(stored);
            if (!ProofFileName.IsMatch(fileName))
            {
                continue;
            }

            try
            {
                var fullPath = Path.Combine(folder, fileName);
                if (File.Exists(fullPath))
                {
                    File.Delete(fullPath);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.LogWarning(ex, "Could not delete proof file {FileName} of a permanently deleted group.", fileName);
            }
        }
    }
}
