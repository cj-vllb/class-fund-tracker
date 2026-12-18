using ClassFundTracker.Data;
using ClassFundTracker.Models;
using ClassFundTracker.Services;
using ClassFundTracker.Tests.Infrastructure;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace ClassFundTracker.Tests.Data;

// TC15 Trash Lifecycle and Retention.
// TrashPolicy holds the 30-day retention rule. Only the Owner moves a group to Trash or restores it
// (GroupController.Delete / Restore); an expired group without financial records can't be restored. The automatic
// cleanup (TrashCleanupService.PurgeExpiredAsync) removes expired groups WITHOUT financial records only. The Owner's
// explicit permanent delete (GroupController.DeletePermanently -> GroupPurge) erases a trashed group with all of
// its records, never another group's records and never user accounts.
[TestFixture]
public class TrashLifecycleTests
{
    private TestDatabase _db = null!;

    [SetUp]
    public void SetUp() => _db = new TestDatabase();

    [TearDown]
    public void TearDown() => _db.Dispose();

    private void SetDeletedAt(Group group, DateTime? deletedAt)
    {
        using var db = _db.CreateContext();
        db.Groups.Where(g => g.GroupId == group.GroupId).ExecuteUpdate(s => s.SetProperty(g => g.DeletedAt, deletedAt));
    }

    private DateTime? DeletedAtOf(Group group)
    {
        using var db = _db.CreateContext();
        return db.Groups.AsNoTracking().Where(g => g.GroupId == group.GroupId).Select(g => g.DeletedAt).Single();
    }

    // A notification and an activity log row for a group, so a purge can be seen to remove them.
    private void AddGroupHistory(Group group, ApplicationUser user)
    {
        using var db = _db.CreateContext();
        db.Notifications.Add(new Notification
        {
            UserId = user.Id, GroupId = group.GroupId, Type = NotificationTypes.MemberJoined, Title = "New member joined", Message = "Someone joined."
        });
        db.ActivityLogs.Add(new ActivityLog
        {
            GroupId = group.GroupId, UserId = user.Id, Action = "Joined", EntityType = "Group", EntityId = group.GroupId, Details = "Joined."
        });
        db.SaveChanges();
    }

    [Test]
    public async Task TC15_TrashLifecycleAndRetention()
    {
        // Arrange
        var owner = _db.AddUser("Olivia Owner");
        var adminUser = _db.AddUser("Adam Admin");
        var memberUser = _db.AddUser("Mark Member");

        // ---------- Step 1: the 30-day retention rule (TrashPolicy) ----------
        // Step 1 - Arrange
        var deletedAt = new DateTime(2026, 1, 1, 8, 30, 0, DateTimeKind.Utc);
        var daysRemainingCases = new (double DaysSinceDeletion, int Expected)[] { (0, 30), (0.5, 30), (1, 29), (29.04, 1), (30, 0), (45, 0) };
        var daysSinceCases = new (double DaysSinceDeletion, int Expected)[] { (0, 0), (0.99, 0), (1, 1), (31.5, 31), (-2, 0) };

        // Step 1 - Act
        var purgeAfter = TrashPolicy.PurgeAfter(deletedAt);
        bool oneSecondBefore = TrashPolicy.IsExpired(deletedAt, deletedAt.AddDays(30).AddSeconds(-1));
        bool atThirtyDays = TrashPolicy.IsExpired(deletedAt, deletedAt.AddDays(30));
        bool recentNow = TrashPolicy.IsExpired(DateTime.UtcNow.AddDays(-1));
        bool oldNow = TrashPolicy.IsExpired(DateTime.UtcNow.AddDays(-31));
        var daysRemaining = daysRemainingCases.Select(c => TrashPolicy.DaysRemaining(deletedAt, deletedAt.AddDays(c.DaysSinceDeletion))).ToList();
        var daysSince = daysSinceCases.Select(c => TrashPolicy.DaysSinceDeleted(deletedAt, deletedAt.AddDays(c.DaysSinceDeletion))).ToList();

        // Step 1 - Assert
        Assert.Multiple(() =>
        {
            Assert.That(TrashPolicy.RetentionDays, Is.EqualTo(30), "Step 1: retention is 30 days");
            Assert.That(purgeAfter, Is.EqualTo(new DateTime(2026, 1, 31, 8, 30, 0, DateTimeKind.Utc)), "Step 1: PurgeAfter = deletion + 30 days");
            Assert.That(oneSecondBefore, Is.False, "Step 1: not expired one second before 30 days");
            Assert.That(atThirtyDays, Is.True, "Step 1: expired at exactly 30 days");
            Assert.That(recentNow, Is.False, "Step 1: without 'now', deleted 1 day ago is not expired");
            Assert.That(oldNow, Is.True, "Step 1: without 'now', deleted 31 days ago is expired");
            for (var i = 0; i < daysRemainingCases.Length; i++)
            {
                Assert.That(daysRemaining[i], Is.EqualTo(daysRemainingCases[i].Expected),
                    $"Step 1: DaysRemaining after {daysRemainingCases[i].DaysSinceDeletion} days (rounds up, never below 0)");
            }
            for (var i = 0; i < daysSinceCases.Length; i++)
            {
                Assert.That(daysSince[i], Is.EqualTo(daysSinceCases[i].Expected),
                    $"Step 1: DaysSinceDeleted after {daysSinceCases[i].DaysSinceDeletion} days (whole days, never below 0)");
            }
        });

        // ---------- Step 2: only the Owner moves a group to Trash; nothing is deleted ----------
        // Step 2 - Arrange
        var group = _db.AddGroup(owner);
        _db.AddMember(group, adminUser, GroupRoles.Admin);

        // Step 2 - Act
        var adminDelete = await TestControllers.Group(_db, adminUser).Delete(group.GroupId, null);
        var ownerDelete = await TestControllers.Group(_db, owner).Delete(group.GroupId, null);

        // Step 2 - Assert
        using (var db = _db.CreateContext())
        {
            Assert.Multiple(() =>
            {
                Assert.That(adminDelete, Is.InstanceOf<StatusCodeResult>().With.Property(nameof(StatusCodeResult.StatusCode)).EqualTo(403), "Step 2: Admin -> 403");
                Assert.That(ownerDelete, Is.InstanceOf<RedirectToActionResult>(), "Step 2: Owner moved it to Trash");
                Assert.That(DeletedAtOf(group), Is.Not.Null, "Step 2: DeletedAt set (soft delete)");
                Assert.That(db.GroupMembers.Count(m => m.GroupId == group.GroupId), Is.EqualTo(2), "Step 2: memberships kept");
                Assert.That(db.ActivityLogs.Count(l => l.GroupId == group.GroupId && l.Action == "Deleted"), Is.EqualTo(1), "Step 2: Deleted log");
            });
        }

        // ---------- Step 3: Restore (Owner only; an expired group without records can't come back) ----------
        // Step 3 - Arrange
        var expiredEmpty = _db.AddGroup(owner, "Expired empty");
        SetDeletedAt(expiredEmpty, DateTime.UtcNow.AddDays(-31));
        var expiredWithRecords = _db.AddGroup(owner, "Expired with records");
        _db.AddSubclass(expiredWithRecords);
        SetDeletedAt(expiredWithRecords, DateTime.UtcNow.AddDays(-31));

        // Step 3 - Act
        var adminRestore = await TestControllers.Group(_db, adminUser).Restore(group.GroupId);
        var ownerRestore = await TestControllers.Group(_db, owner).Restore(group.GroupId);
        var expiredEmptyRestore = TestControllers.Group(_db, owner);
        await expiredEmptyRestore.Restore(expiredEmpty.GroupId);
        var expiredWithRecordsRestore = await TestControllers.Group(_db, owner).Restore(expiredWithRecords.GroupId);

        // Step 3 - Assert
        using (var db = _db.CreateContext())
        {
            Assert.Multiple(() =>
            {
                Assert.That(adminRestore, Is.InstanceOf<StatusCodeResult>().With.Property(nameof(StatusCodeResult.StatusCode)).EqualTo(403), "Step 3: Admin -> 403");
                Assert.That(ownerRestore, Is.InstanceOf<RedirectToActionResult>(), "Step 3: Owner restored a recent group");
                Assert.That(DeletedAtOf(group), Is.Null, "Step 3: recent group out of Trash");
                Assert.That(db.ActivityLogs.Count(l => l.GroupId == group.GroupId && l.Action == "Restored"), Is.EqualTo(1), "Step 3: Restored log");
                Assert.That(expiredEmptyRestore.TempData["Error"], Does.Contain("can no longer be restored"), "Step 3: expired empty group refused");
                Assert.That(DeletedAtOf(expiredEmpty), Is.Not.Null, "Step 3: expired empty group stays in Trash");
                Assert.That(expiredWithRecordsRestore, Is.InstanceOf<RedirectToActionResult>(), "Step 3: expired group with records restored");
                Assert.That(DeletedAtOf(expiredWithRecords), Is.Null, "Step 3: a group with records stays restorable after 30 days");
            });
        }

        // ---------- Step 4: the automatic cleanup removes only expired groups without financial records ----------
        // Step 4 - Arrange: the expired empty group gets a member, a notification and a log, which go with it.
        _db.AddMember(expiredEmpty, memberUser);
        AddGroupHistory(expiredEmpty, memberUser);
        var expiredFinancial = _db.AddGroup(owner, "Expired with a Subclass");
        _db.AddSubclass(expiredFinancial);
        SetDeletedAt(expiredFinancial, DateTime.UtcNow.AddDays(-31));
        var recentEmpty = _db.AddGroup(owner, "Recently deleted");
        SetDeletedAt(recentEmpty, DateTime.UtcNow.AddDays(-29));

        var services = new ServiceCollection();
        services.AddScoped<ApplicationDbContext>(_ => _db.CreateContext());
        await using var provider = services.BuildServiceProvider();
        var cleanup = new TrashCleanupService(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<TrashCleanupService>.Instance);

        // Step 4 - Act
        var purgedCount = await cleanup.PurgeExpiredAsync(CancellationToken.None);

        // Step 4 - Assert
        using (var db = _db.CreateContext())
        {
            Assert.Multiple(() =>
            {
                Assert.That(purgedCount, Is.EqualTo(1), "Step 4: exactly one group purged");
                Assert.That(db.Groups.Any(g => g.GroupId == expiredEmpty.GroupId), Is.False, "Step 4: expired empty group removed");
                Assert.That(db.GroupMembers.Any(m => m.GroupId == expiredEmpty.GroupId), Is.False, "Step 4: its memberships removed");
                Assert.That(db.Notifications.Any(n => n.GroupId == expiredEmpty.GroupId), Is.False, "Step 4: its notifications removed");
                Assert.That(db.ActivityLogs.Any(l => l.GroupId == expiredEmpty.GroupId), Is.False, "Step 4: its activity logs removed");
                Assert.That(db.Groups.Any(g => g.GroupId == expiredFinancial.GroupId), Is.True, "Step 4: expired group with a Subclass is never purged automatically");
                Assert.That(db.Groups.Any(g => g.GroupId == recentEmpty.GroupId), Is.True, "Step 4: group in Trash for under 30 days kept");
                Assert.That(db.Users.Any(u => u.Id == memberUser.Id), Is.True, "Step 4: user accounts are never removed");
            });
        }

        // ---------- Step 5: the Owner's permanent delete erases one trashed group with all of its records ----------
        // Step 5 - Arrange
        var target = _db.AddGroup(owner, "To be erased");
        var targetMember = _db.AddMember(target, memberUser);
        var targetFund = _db.AddSubclass(target, involvedMembers: new[] { targetMember });
        var targetPayment = _db.AddContribution(targetFund, targetMember, 500m, "Approved");
        AddGroupHistory(target, memberUser);
        using (var setup = _db.CreateContext())
        {
            setup.NotificationPreferences.Add(new NotificationPreference
            {
                GroupMemberId = targetMember.GroupMemberId, Type = NotificationTypes.ContributionApproved, IsEnabled = false
            });
            await setup.SaveChangesAsync();
        }
        SetDeletedAt(target, DateTime.UtcNow);

        var survivor = _db.AddGroup(owner, "Must survive");
        var survivorMember = _db.AddMember(survivor, memberUser);
        var survivorFund = _db.AddSubclass(survivor);
        var survivorPayment = _db.AddContribution(survivorFund, survivorMember, 500m, "Approved");
        int usersBefore;
        using (var db = _db.CreateContext())
        {
            usersBefore = db.Users.Count();
        }

        // Step 5 - Act
        var notInTrash = await TestControllers.Group(_db, owner).DeletePermanently(survivor.GroupId);
        var erased = await TestControllers.Group(_db, owner).DeletePermanently(target.GroupId);

        // Step 5 - Assert
        using (var db = _db.CreateContext())
        {
            var t = target.GroupId;
            Assert.Multiple(() =>
            {
                Assert.That(notInTrash, Is.InstanceOf<NotFoundResult>(), "Step 5: a group not in Trash can't be deleted permanently");
                Assert.That(erased, Is.InstanceOf<RedirectToActionResult>(), "Step 5: trashed group deleted");

                Assert.That(db.Groups.Any(g => g.GroupId == t), Is.False, "Step 5: group removed");
                Assert.That(db.GroupMembers.Any(m => m.GroupId == t), Is.False, "Step 5: memberships removed");
                Assert.That(db.Funds.Any(f => f.GroupId == t), Is.False, "Step 5: Subclasses removed");
                Assert.That(db.FundMembers.Any(fm => fm.FundId == targetFund.FundId), Is.False, "Step 5: member selections removed");
                Assert.That(db.Obligations.Any(o => o.FundId == targetFund.FundId), Is.False, "Step 5: obligations removed");
                Assert.That(db.Contributions.Any(c => c.ContributionId == targetPayment.ContributionId), Is.False, "Step 5: payments removed");
                Assert.That(db.FinancialTransactions.Any(x => x.GroupId == t), Is.False, "Step 5: ledger entries removed");
                Assert.That(db.Notifications.Any(n => n.GroupId == t), Is.False, "Step 5: notifications removed");
                Assert.That(db.NotificationPreferences.Any(p => p.GroupMemberId == targetMember.GroupMemberId), Is.False, "Step 5: notification settings removed");
                Assert.That(db.ActivityLogs.Any(l => l.GroupId == t), Is.False, "Step 5: activity logs removed");

                Assert.That(db.Groups.Any(g => g.GroupId == survivor.GroupId), Is.True, "Step 5: other group kept");
                Assert.That(db.Contributions.Any(c => c.ContributionId == survivorPayment.ContributionId), Is.True, "Step 5: other group's payment kept");
                Assert.That(db.FinancialTransactions.Count(x => x.GroupId == survivor.GroupId), Is.EqualTo(1), "Step 5: other group's ledger kept");
                Assert.That(db.Users.Count(), Is.EqualTo(usersBefore), "Step 5: user accounts are never removed");
            });
        }
    }
}
