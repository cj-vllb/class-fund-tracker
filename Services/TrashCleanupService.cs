using ClassFundTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Services;

// Background job: once a group has been in Trash for TrashPolicy.RetentionDays it becomes eligible
// for permanent deletion and this service removes it. The rule lives on the server, not in the UI.
//
// Safety: a group that has semesters, funds, obligations or transactions is NEVER deleted here
// (same rule as GroupController.DeletePermanently). Those groups stay in Trash, still restorable.
public class TrashCleanupService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(6);

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<TrashCleanupService> _log;

    public TrashCleanupService(IServiceScopeFactory scopes, ILogger<TrashCleanupService> log)
    {
        _scopes = scopes;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Small delay so startup (and any pending migration) finishes first.
        try { await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PurgeExpiredAsync(stoppingToken);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                // Never crash the app because the cleanup failed; try again next cycle.
                _log.LogError(ex, "Trash cleanup failed.");
            }

            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    public async Task<int> PurgeExpiredAsync(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var cutoff = DateTime.UtcNow.AddDays(-TrashPolicy.RetentionDays);

        // Expired AND without any financial record.
        var expiredIds = await db.Groups
            .Where(g => g.DeletedAt != null && g.DeletedAt <= cutoff)
            .Where(g => !db.Semesters.Any(s => s.GroupId == g.GroupId)
                     && !db.Funds.Any(f => f.GroupId == g.GroupId)
                     && !db.FinancialTransactions.Any(t => t.GroupId == g.GroupId)
                     && !db.Obligations.Any(o => o.GroupMember.GroupId == g.GroupId))
            .Select(g => g.GroupId)
            .ToListAsync(ct);

        var removed = 0;
        foreach (var id in expiredIds)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            try
            {
                // All foreign keys are Restrict, so children go first.
                db.Notifications.RemoveRange(await db.Notifications.Where(n => n.GroupId == id).ToListAsync(ct));
                db.NotificationPreferences.RemoveRange(await db.NotificationPreferences.Where(p => p.GroupMember.GroupId == id).ToListAsync(ct));
                db.ActivityLogs.RemoveRange(await db.ActivityLogs.Where(l => l.GroupId == id).ToListAsync(ct));
                db.GroupMembers.RemoveRange(await db.GroupMembers.Where(m => m.GroupId == id).ToListAsync(ct));
                db.Groups.Remove(await db.Groups.FirstAsync(g => g.GroupId == id, ct));
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                removed++;
            }
            catch (DbUpdateException ex)
            {
                await tx.RollbackAsync(ct);
                db.ChangeTracker.Clear();
                _log.LogWarning(ex, "Could not purge expired group {GroupId}; it will be retried.", id);
            }
        }

        if (removed > 0) _log.LogInformation("Trash cleanup removed {Count} expired group(s).", removed);
        return removed;
    }
}
