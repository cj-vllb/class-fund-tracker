using System.Globalization;
using System.Reflection;
using ClassFundTracker.Controllers;
using ClassFundTracker.Services;
using ClassFundTracker.Tests.Infrastructure;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Tests.Data;

// TC16 Notification Preferences.
// NotificationSettings defines which notification categories can be switched off and which ones each REAL group
// role can receive. A member saves their own choices (DashboardController.SaveNotificationSettings, validated
// against their current role) and can restore the defaults (RestoreNotificationDefaults). NotificationService
// then skips a switched-off type for that member in that group; every other type is still delivered.
[TestFixture]
public class NotificationPreferenceTests
{
    private TestDatabase _db = null!;

    [SetUp]
    public void SetUp() => _db = new TestDatabase();

    [TearDown]
    public void TearDown() => _db.Dispose();

    private static List<string> KeysFor(string role) => NotificationSettings.For(role).Select(c => c.Key).ToList();

    [Test]
    public async Task TC16_NotificationPreferences()
    {
        // Arrange
        var owner = _db.AddUser("Olivia Owner");
        var memberUser = _db.AddUser("Mark Member");
        var group = _db.AddGroup(owner);
        var member = _db.AddMember(group, memberUser);
        var tshirt = _db.AddSubclass(group, amountPerMember: 500m);
        var fieldTrip = _db.AddSubclass(group, amountPerMember: 500m);

        Task<IActionResult> Save(DashboardController controller, IEnumerable<string> shown, IEnumerable<string> enabled) =>
            controller.SaveNotificationSettings(new SaveNotificationSettingsViewModel
            {
                GroupId = group.GroupId, Categories = shown.ToList(), Enabled = enabled.ToList()
            });

        int ApprovedNotificationsForMember()
        {
            using var db = _db.CreateContext();
            return db.Notifications.Count(n => n.UserId == memberUser.Id && n.Type == NotificationTypes.ContributionApproved);
        }

        // ---------- Step 1: the categories each role can receive, and the settings catalogue itself ----------
        // Step 1 - Arrange
        var allTypes = typeof(NotificationTypes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToList();
        var approvedCategory = NotificationSettings.Categories.Single(c => c.Key == "ContributionApproved");
        var joinedCategory = NotificationSettings.Categories.Single(c => c.Key == "MemberJoined");

        // Step 1 - Act
        var ownerKeys = KeysFor(GroupRoles.Owner);
        var adminKeys = KeysFor(GroupRoles.Admin);
        var memberKeys = KeysFor(GroupRoles.Member);
        var unknownRoleKeys = new[] { "", "owner", "Moderator" }.ToDictionary(r => r, KeysFor);
        var categoryKeys = NotificationSettings.Categories.Select(c => c.Key).ToList();
        var categoryTypes = NotificationSettings.Categories.SelectMany(c => c.Types).ToList();
        var adminRoleTypes = NotificationSettings.Categories.Single(c => c.Key == "AdminRole").Types;
        var ownerApprovedText = NotificationSettings.DescriptionFor(approvedCategory, GroupRoles.Owner);
        var adminApprovedText = NotificationSettings.DescriptionFor(approvedCategory, GroupRoles.Admin);
        var memberApprovedText = NotificationSettings.DescriptionFor(approvedCategory, GroupRoles.Member);
        var ownerJoinedText = NotificationSettings.DescriptionFor(joinedCategory, GroupRoles.Owner);

        // Step 1 - Assert
        Assert.Multiple(() =>
        {
            Assert.That(ownerKeys, Is.EquivalentTo(new[]
            {
                "ContributionSubmitted", "ContributionApproved", "ContributionRejected", "PaymentRecorded",
                "SubclassCreated", "SubclassUpdated", "MemberJoined", "MemberLeft", "MemberRemoved"
            }), "Step 1: Owner categories (manager and owner ones, no AdminRole)");
            Assert.That(adminKeys, Is.EquivalentTo(new[]
            {
                "ContributionSubmitted", "ContributionApproved", "ContributionRejected", "PaymentRecorded",
                "SubclassCreated", "SubclassUpdated", "MemberJoined", "MemberLeft", "AdminRole"
            }), "Step 1: Admin categories (manager ones and AdminRole, no MemberRemoved)");
            Assert.That(memberKeys, Is.EquivalentTo(new[]
            {
                "ContributionApproved", "ContributionRejected", "PaymentRecorded", "SubclassCreated", "SubclassUpdated", "AdminRole"
            }), "Step 1: Member categories");
            foreach (var (role, keys) in unknownRoleKeys)
            {
                Assert.That(keys, Is.EquivalentTo(memberKeys), $"Step 1: unknown role \"{role}\" gets only the Member categories");
            }
            Assert.That(ownerKeys, Is.EqualTo(categoryKeys.Where(ownerKeys.Contains).ToList()), "Step 1: For keeps the category order");
            Assert.That(categoryKeys, Is.Unique, "Step 1: category keys are unique");
            Assert.That(categoryTypes, Is.Unique, "Step 1: each notification type belongs to exactly one category");
            Assert.That(NotificationSettings.ConfigurableTypes, Is.EquivalentTo(allTypes.Where(t => t != NotificationTypes.AddedToGroup)),
                "Step 1: every type except AddedToGroup can be switched off");
            Assert.That(NotificationSettings.ConfigurableTypes, Does.Not.Contain(NotificationTypes.AddedToGroup), "Step 1: AddedToGroup is always delivered");
            Assert.That(adminRoleTypes, Is.EquivalentTo(new[] { NotificationTypes.PromotedToAdmin, NotificationTypes.RemovedAsAdmin }),
                "Step 1: AdminRole covers promotion and removal");
            Assert.That(ownerApprovedText, Is.EqualTo(approvedCategory.OwnerDescription), "Step 1: Owner sees the owner description");
            Assert.That(ownerApprovedText, Is.Not.EqualTo(approvedCategory.Description), "Step 1: owner description differs from the normal one");
            Assert.That(adminApprovedText, Is.EqualTo(approvedCategory.Description), "Step 1: Admin sees the normal description");
            Assert.That(memberApprovedText, Is.EqualTo(approvedCategory.Description), "Step 1: Member sees the normal description");
            Assert.That(joinedCategory.OwnerDescription, Is.Null, "Step 1: MemberJoined has no owner description");
            Assert.That(ownerJoinedText, Is.EqualTo(joinedCategory.Description), "Step 1: without an owner text, the Owner sees the normal description");
        });

        // ---------- Step 2: invalid settings forms are refused and save nothing ----------
        // Step 2 - Act
        var unknownKey = TestControllers.Dashboard(_db, memberUser);
        await Save(unknownKey, memberKeys.Append("Bogus"), memberKeys);
        var enabledNotShown = TestControllers.Dashboard(_db, memberUser);
        await Save(enabledNotShown, memberKeys.Where(k => k != "PaymentRecorded"), new[] { "PaymentRecorded" });
        var wrongRole = TestControllers.Dashboard(_db, memberUser);
        await Save(wrongRole, ownerKeys, ownerKeys);

        // Step 2 - Assert
        using (var db = _db.CreateContext())
        {
            Assert.Multiple(() =>
            {
                Assert.That(unknownKey.TempData["Error"], Does.Contain("aren't valid"), "Step 2: unknown category refused");
                Assert.That(enabledNotShown.TempData["Error"], Does.Contain("aren't valid"), "Step 2: enabled category that was not on the form refused");
                Assert.That(wrongRole.TempData["Error"], Does.Contain("role in this group has changed"), "Step 2: form for another role refused");
                Assert.That(db.NotificationPreferences.Count(), Is.Zero, "Step 2: nothing saved");
            });
        }

        // ---------- Step 3: a switched-off type is not delivered; other types still are ----------
        // Step 3 - Arrange
        var firstPayment = _db.AddContribution(tshirt, member, 300m, "Waiting for Approval");

        // Step 3 - Act
        var saved = await Save(TestControllers.Dashboard(_db, memberUser), memberKeys, memberKeys.Where(k => k != "ContributionApproved"));
        await TestControllers.Dashboard(_db, owner).ApproveContribution(firstPayment.ContributionId);
        await TestControllers.Dashboard(_db, owner).RecordPayment(new RecordPaymentViewModel
        {
            FundId = fieldTrip.FundId, GroupMemberId = member.GroupMemberId, Amount = "100",
            PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        });

        // Step 3 - Assert
        using (var db = _db.CreateContext())
        {
            var off = await db.NotificationPreferences.Where(p => p.GroupMemberId == member.GroupMemberId)
                .Select(p => new { p.Type, p.IsEnabled }).ToListAsync();
            Assert.Multiple(() =>
            {
                Assert.That(saved, Is.InstanceOf<RedirectToActionResult>(), "Step 3: settings saved");
                Assert.That(off.Select(p => p.Type), Is.EqualTo(new[] { NotificationTypes.ContributionApproved }), "Step 3: only the switched-off type is stored");
                Assert.That(off.All(p => !p.IsEnabled), Is.True, "Step 3: stored as disabled");
                Assert.That(db.Contributions.Single(c => c.ContributionId == firstPayment.ContributionId).Status, Is.EqualTo("Approved"), "Step 3: the payment was approved");
                Assert.That(ApprovedNotificationsForMember(), Is.Zero, "Step 3: no 'Payment approved' notification after switching it off");
                Assert.That(db.Notifications.Count(n => n.UserId == memberUser.Id && n.Type == NotificationTypes.PaymentRecorded), Is.EqualTo(1),
                    "Step 3: other types are still delivered");
            });
        }

        // ---------- Step 4: Restore Defaults turns everything back on ----------
        // Step 4 - Arrange
        var secondPayment = _db.AddContribution(tshirt, member, 200m, "Waiting for Approval");

        // Step 4 - Act
        var restored = await TestControllers.Dashboard(_db, memberUser).RestoreNotificationDefaults(group.GroupId);
        await TestControllers.Dashboard(_db, owner).ApproveContribution(secondPayment.ContributionId);

        // Step 4 - Assert
        using (var db = _db.CreateContext())
        {
            Assert.Multiple(() =>
            {
                Assert.That(restored, Is.InstanceOf<RedirectToActionResult>(), "Step 4: defaults restored");
                Assert.That(db.NotificationPreferences.Count(p => p.GroupMemberId == member.GroupMemberId), Is.Zero, "Step 4: no switched-off types left");
                Assert.That(ApprovedNotificationsForMember(), Is.EqualTo(1), "Step 4: 'Payment approved' is delivered again");
            });
        }
    }
}
