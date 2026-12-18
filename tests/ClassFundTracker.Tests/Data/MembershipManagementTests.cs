using ClassFundTracker.Models;
using ClassFundTracker.Services;
using ClassFundTracker.Tests.Infrastructure;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Tests.Data;

// TC13 Membership Management.
// Leave (GroupController.Leave), Remove Member (DashboardController.RemoveMember) and Manage Administrators
// (DashboardController.AddAdmins) applied through the real actions. A membership is never deleted: it is switched
// off, so history stays linked. The Owner can't leave or be removed and the Owner role is never changed; Admins can
// be removed or demoted only by the Owner. GroupMembershipRules.HasOtherManagerAsync guards against a group without
// an active Owner/Admin. (The CanRemove role grid itself is TC03.)
[TestFixture]
public class MembershipManagementTests
{
    private TestDatabase _db = null!;

    [SetUp]
    public void SetUp() => _db = new TestDatabase();

    [TearDown]
    public void TearDown() => _db.Dispose();

    [Test]
    public async Task TC13_MembershipManagement()
    {
        // Arrange
        var owner = _db.AddUser("Olivia Owner");
        var adminUser = _db.AddUser("Adam Admin");
        var secondAdminUser = _db.AddUser("Bea Admin");
        var leaverUser = _db.AddUser("Leo Leaver");
        var removedUser = _db.AddUser("Rita Removed");
        var memberUser = _db.AddUser("Mark Member");

        var group = _db.AddGroup(owner);
        var ownerRow = _db.OwnerMembership(group);
        var admin = _db.AddMember(group, adminUser, GroupRoles.Admin);
        var secondAdmin = _db.AddMember(group, secondAdminUser, GroupRoles.Admin);
        var leaver = _db.AddMember(group, leaverUser);
        var removed = _db.AddMember(group, removedUser);
        var member = _db.AddMember(group, memberUser);

        // The leaver has paid into a Subclass: that history must survive leaving.
        var fund = _db.AddSubclass(group, amountPerMember: 500m);
        var leaverPayment = _db.AddContribution(fund, leaver, 500m, "Approved");

        GroupMember Row(int groupMemberId)
        {
            using var db = _db.CreateContext();
            return db.GroupMembers.AsNoTracking().Single(m => m.GroupMemberId == groupMemberId);
        }

        // ---------- Step 1: the Owner can't leave; a Member leaves and keeps their history ----------
        // Step 1 - Act
        var ownerLeave = TestControllers.Group(_db, owner);
        await ownerLeave.Leave(group.GroupId);
        var leaveResult = await TestControllers.Group(_db, leaverUser).Leave(group.GroupId);

        // Step 1 - Assert
        using (var db = _db.CreateContext())
        {
            var leftRow = Row(leaver.GroupMemberId);
            var notifiedLeft = await db.Notifications.Where(n => n.Type == NotificationTypes.MemberLeft).Select(n => n.UserId).ToListAsync();
            Assert.Multiple(() =>
            {
                Assert.That(ownerLeave.TempData["Error"], Does.Contain("You own this group"), "Step 1: Owner can't leave");
                Assert.That(Row(ownerRow.GroupMemberId).IsActive, Is.True, "Step 1: Owner still active");
                Assert.That(leaveResult, Is.InstanceOf<RedirectToActionResult>(), "Step 1: Member left");
                Assert.That(leftRow.IsActive, Is.False, "Step 1: membership switched off, not deleted");
                Assert.That(leftRow.Role, Is.EqualTo(GroupRoles.Member), "Step 1: role reset to Member");
                Assert.That(db.Contributions.Any(c => c.ContributionId == leaverPayment.ContributionId), Is.True, "Step 1: payment history kept");
                Assert.That(db.FinancialTransactions.Count(t => t.ContributionId == leaverPayment.ContributionId), Is.EqualTo(1), "Step 1: ledger entry kept");
                Assert.That(db.ActivityLogs.Count(l => l.Action == "Left" && l.EntityId == leaver.GroupMemberId), Is.EqualTo(1), "Step 1: Left log");
                Assert.That(notifiedLeft, Is.EquivalentTo(new[] { owner.Id, adminUser.Id, secondAdminUser.Id }), "Step 1: managers told a member left");
            });
        }

        // ---------- Step 2: Remove Member follows the role rules ----------
        // Step 2 - Act
        var removeMember = await TestControllers.Dashboard(_db, adminUser).RemoveMember(group.GroupId, removed.GroupMemberId);
        var removeAdmin = TestControllers.Dashboard(_db, adminUser);
        await removeAdmin.RemoveMember(group.GroupId, secondAdmin.GroupMemberId);
        var removeOwner = TestControllers.Dashboard(_db, adminUser);
        await removeOwner.RemoveMember(group.GroupId, ownerRow.GroupMemberId);
        var removeSelf = TestControllers.Dashboard(_db, adminUser);
        await removeSelf.RemoveMember(group.GroupId, admin.GroupMemberId);
        var memberRemove = await TestControllers.Dashboard(_db, memberUser).RemoveMember(group.GroupId, secondAdmin.GroupMemberId);

        // Step 2 - Assert
        using (var db = _db.CreateContext())
        {
            Assert.Multiple(() =>
            {
                Assert.That(removeMember, Is.InstanceOf<RedirectToActionResult>(), "Step 2: Admin removes a Member");
                Assert.That(Row(removed.GroupMemberId).IsActive, Is.False, "Step 2: removed Member switched off");
                Assert.That(db.ActivityLogs.Count(l => l.Action == "Removed" && l.EntityId == removed.GroupMemberId), Is.EqualTo(1), "Step 2: Removed log");
                Assert.That(db.Notifications.Count(n => n.UserId == owner.Id && n.Type == NotificationTypes.MemberRemoved), Is.EqualTo(1),
                    "Step 2: the Owner is told about a removal made by an Admin");

                Assert.That(removeAdmin.TempData["Error"], Is.EqualTo("Only the group owner can remove an administrator."), "Step 2: Admin can't remove an Admin");
                Assert.That(removeOwner.TempData["Error"], Is.EqualTo("The group owner can't be removed."), "Step 2: nobody removes the Owner");
                Assert.That(removeSelf.TempData["Error"], Does.StartWith("You can't remove yourself"), "Step 2: nobody removes themselves");
                Assert.That(memberRemove, Is.InstanceOf<StatusCodeResult>().With.Property(nameof(StatusCodeResult.StatusCode)).EqualTo(403), "Step 2: Member -> 403");
                Assert.That(Row(secondAdmin.GroupMemberId).IsActive, Is.True, "Step 2: second Admin still active");
                Assert.That(Row(ownerRow.GroupMemberId).IsActive, Is.True, "Step 2: Owner still active");
                Assert.That(Row(admin.GroupMemberId).IsActive, Is.True, "Step 2: acting Admin still active");
            });
        }

        // ---------- Step 3: Manage Administrators ----------
        // Step 3 - Act
        // An Admin promotes a Member; the Owner's id sent in the form must be ignored.
        var promote = await TestControllers.Dashboard(_db, adminUser).AddAdmins(group.GroupId,
            memberIds: new List<int> { secondAdmin.GroupMemberId, member.GroupMemberId, ownerRow.GroupMemberId },
            initialAdminIds: new List<int> { secondAdmin.GroupMemberId });
        // An Admin tries to demote another Admin.
        var adminDemote = TestControllers.Dashboard(_db, adminUser);
        await adminDemote.AddAdmins(group.GroupId,
            memberIds: new List<int> { member.GroupMemberId },
            initialAdminIds: new List<int> { secondAdmin.GroupMemberId, member.GroupMemberId });
        // The Owner demotes that Admin.
        var ownerDemote = await TestControllers.Dashboard(_db, owner).AddAdmins(group.GroupId,
            memberIds: new List<int> { admin.GroupMemberId, member.GroupMemberId },
            initialAdminIds: new List<int> { admin.GroupMemberId, secondAdmin.GroupMemberId, member.GroupMemberId });
        // The Owner saves without changes.
        var noChange = TestControllers.Dashboard(_db, owner);
        await noChange.AddAdmins(group.GroupId,
            memberIds: new List<int> { admin.GroupMemberId, member.GroupMemberId },
            initialAdminIds: new List<int> { admin.GroupMemberId, member.GroupMemberId });

        // Step 3 - Assert
        using (var db = _db.CreateContext())
        {
            Assert.Multiple(() =>
            {
                Assert.That(promote, Is.InstanceOf<RedirectToActionResult>(), "Step 3: promotion saved");
                Assert.That(Row(member.GroupMemberId).Role, Is.EqualTo(GroupRoles.Admin), "Step 3: Admin promoted a Member");
                Assert.That(db.ActivityLogs.Count(l => l.Action == "Promoted" && l.EntityId == member.GroupMemberId), Is.EqualTo(1), "Step 3: Promoted log");
                Assert.That(db.Notifications.Count(n => n.UserId == memberUser.Id && n.Type == NotificationTypes.PromotedToAdmin), Is.EqualTo(1), "Step 3: promoted member notified");

                Assert.That(adminDemote.TempData["Error"], Is.EqualTo("Only the group owner can remove an administrator."), "Step 3: Admin can't demote");

                Assert.That(ownerDemote, Is.InstanceOf<RedirectToActionResult>(), "Step 3: Owner's demotion saved");
                Assert.That(Row(secondAdmin.GroupMemberId).Role, Is.EqualTo(GroupRoles.Member), "Step 3: Owner demoted the Admin");
                Assert.That(db.ActivityLogs.Count(l => l.Action == "Demoted" && l.EntityId == secondAdmin.GroupMemberId), Is.EqualTo(1), "Step 3: Demoted log");
                Assert.That(db.Notifications.Count(n => n.UserId == secondAdminUser.Id && n.Type == NotificationTypes.RemovedAsAdmin), Is.EqualTo(1), "Step 3: demoted Admin notified");

                Assert.That(noChange.TempData["Error"], Is.EqualTo("No administrator changes were made."), "Step 3: no changes reported");
                Assert.That(Row(ownerRow.GroupMemberId).Role, Is.EqualTo(GroupRoles.Owner), "Step 3: the Owner role is never changed");
            });
        }

        // ---------- Step 4: HasOtherManagerAsync, the "never without a manager" rule ----------
        // Step 4 - Arrange: active managers are now the Owner, the Admin and the promoted member; an inactive
        // former Admin must not count.
        _db.AddMember(group, _db.AddUser("Former Admin"), GroupRoles.Admin, isActive: false);

        // Step 4 - Act
        bool withoutOwner, withoutAnyActiveManager;
        using (var db = _db.CreateContext())
        {
            withoutOwner = await GroupMembershipRules.HasOtherManagerAsync(db, group.GroupId, new[] { ownerRow.GroupMemberId });
            withoutAnyActiveManager = await GroupMembershipRules.HasOtherManagerAsync(db, group.GroupId,
                new[] { ownerRow.GroupMemberId, admin.GroupMemberId, member.GroupMemberId });
        }

        // Step 4 - Assert
        Assert.Multiple(() =>
        {
            Assert.That(withoutOwner, Is.True, "Step 4: another active manager remains without the Owner");
            Assert.That(withoutAnyActiveManager, Is.False, "Step 4: no active manager left (inactive Admins don't count)");
        });
    }
}
