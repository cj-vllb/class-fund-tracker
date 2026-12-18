using ClassFundTracker.Models;
using ClassFundTracker.Services;
using ClassFundTracker.Tests.Infrastructure;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Tests.Data;

// TC14 Subclass Management.
// Admins create and edit Subclasses (DashboardController.CreateSubclass / EditSubclass): only active members of the
// same group can be selected, a member with payments stays selected, and the amount owed can't drop below what a
// member already paid or submitted. DeleteSubclass offers two modes: "archive" keeps every payment and ledger entry
// (refused while a payment waits for approval) and can be undone with RestoreSubclass; "permanent" needs an
// explicit confirmation and then removes the Subclass with all of its own records, never another Subclass's.
[TestFixture]
public class SubclassManagementTests
{
    private TestDatabase _db = null!;

    [SetUp]
    public void SetUp() => _db = new TestDatabase();

    [TearDown]
    public void TearDown() => _db.Dispose();

    [Test]
    public async Task TC14_SubclassManagement()
    {
        // Arrange
        var owner = _db.AddUser("Olivia Owner");
        var adminUser = _db.AddUser("Adam Admin");
        var firstUser = _db.AddUser("Mark Member");
        var secondUser = _db.AddUser("Nina Member");
        var group = _db.AddGroup(owner);
        _db.AddMember(group, adminUser, GroupRoles.Admin);
        var first = _db.AddMember(group, firstUser);
        var second = _db.AddMember(group, secondUser);
        var inactive = _db.AddMember(group, _db.AddUser("Ivan Inactive"), isActive: false);
        var outsider = _db.AddMember(_db.AddGroup(_db.AddUser("Oscar Other"), "BSCS 1-B"), _db.AddUser("Paula Outsider"));

        CreateSubclassViewModel CreateForm(string name, string frequency, params int[] memberIds) => new()
        {
            GroupId = group.GroupId, Name = name, Description = "Printed class shirts", Frequency = frequency,
            AmountPerMember = "500", Status = "Active", MemberIds = memberIds.ToList()
        };

        EditSubclassViewModel EditForm(int fundId, string amount, params int[] memberIds) => new()
        {
            FundId = fundId, Name = "Class T-shirt", Description = "Printed class shirts", AmountPerMember = amount,
            Frequency = "Monthly", Status = "Active", MemberIds = memberIds.ToList()
        };

        List<decimal> LedgerAmounts()
        {
            using var db = _db.CreateContext();
            return db.FinancialTransactions.Where(t => t.GroupId == group.GroupId)
                .Select(t => t.Type == "Income" ? t.Amount : -t.Amount).ToList();
        }

        // ---------- Step 1: an Admin creates a Subclass; only active members of this group are selected ----------
        // Step 1 - Act
        var created = await TestControllers.Dashboard(_db, adminUser).CreateSubclass(
            CreateForm("Class T-shirt", "Monthly", first.GroupMemberId, second.GroupMemberId, inactive.GroupMemberId, outsider.GroupMemberId));

        // Step 1 - Assert
        Assert.That(created, Is.InstanceOf<RedirectToActionResult>(), "Step 1 (precondition): Subclass created");

        Fund fund;
        using (var db = _db.CreateContext())
        {
            fund = await db.Funds.AsNoTracking().SingleAsync();
            var selected = await db.FundMembers.Where(fm => fm.FundId == fund.FundId).Select(fm => fm.GroupMemberId).ToListAsync();
            var notified = await db.Notifications.Where(n => n.Type == NotificationTypes.SubclassCreated).Select(n => n.UserId).ToListAsync();
            Assert.Multiple(() =>
            {
                Assert.That(fund.GroupId, Is.EqualTo(group.GroupId), "Step 1: belongs to the group");
                Assert.That(fund.ContributionType, Is.EqualTo("Recurring"), "Step 1: a frequency makes it Recurring");
                Assert.That(fund.Frequency, Is.EqualTo("Monthly"), "Step 1: frequency saved");
                Assert.That(fund.AmountPerPeriod, Is.EqualTo(500m), "Step 1: amount per member");
                Assert.That(fund.Status, Is.EqualTo("Active"), "Step 1: status");
                Assert.That(fund.CreatedById, Is.EqualTo(adminUser.Id), "Step 1: created by the Admin");
                Assert.That(selected, Is.EquivalentTo(new[] { first.GroupMemberId, second.GroupMemberId }),
                    "Step 1: inactive and other-group members are dropped from the selection");
                Assert.That(db.ActivityLogs.Count(l => l.Action == "Created" && l.EntityType == "Fund"), Is.EqualTo(1), "Step 1: Created log");
                Assert.That(notified, Is.EquivalentTo(new[] { firstUser.Id, secondUser.Id }), "Step 1: selected members told");
            });
        }

        // ---------- Step 2: invalid creations are refused ----------
        // Step 2 - Act
        var duplicate = await TestControllers.Dashboard(_db, adminUser).CreateSubclass(CreateForm("Class T-shirt", "OneTime", first.GroupMemberId));
        var badFrequency = await TestControllers.Dashboard(_db, adminUser).CreateSubclass(CreateForm("Field trip", "Daily", first.GroupMemberId));
        var noValidMembers = await TestControllers.Dashboard(_db, adminUser).CreateSubclass(
            CreateForm("Field trip", "OneTime", inactive.GroupMemberId, outsider.GroupMemberId));
        var byMember = await TestControllers.Dashboard(_db, firstUser).CreateSubclass(CreateForm("Field trip", "OneTime", first.GroupMemberId));

        // Step 2 - Assert
        using (var db = _db.CreateContext())
        {
            Assert.Multiple(() =>
            {
                Assert.That(duplicate, Is.InstanceOf<ViewResult>(), "Step 2: duplicate title refused");
                Assert.That(badFrequency, Is.InstanceOf<ViewResult>(), "Step 2: unknown frequency refused");
                Assert.That(noValidMembers, Is.InstanceOf<ViewResult>(), "Step 2: no valid member selected refused");
                Assert.That(byMember, Is.InstanceOf<StatusCodeResult>().With.Property(nameof(StatusCodeResult.StatusCode)).EqualTo(403), "Step 2: Member -> 403");
                Assert.That(db.Funds.Count(), Is.EqualTo(1), "Step 2: no Subclass added");
            });
        }

        // ---------- Step 3: editing keeps amounts and selections consistent with existing payments ----------
        // Step 3 - Arrange: the first member already paid 300 of the 500.
        _db.AddContribution(fund, first, 300m, "Approved");

        // Step 3 - Act
        var tooLow = await TestControllers.Dashboard(_db, adminUser).EditSubclass(EditForm(fund.FundId, "250", first.GroupMemberId, second.GroupMemberId));
        // The first member is unticked, but has a payment, so they must stay selected.
        var edited = await TestControllers.Dashboard(_db, adminUser).EditSubclass(EditForm(fund.FundId, "600", second.GroupMemberId));

        // Step 3 - Assert
        using (var db = _db.CreateContext())
        {
            var saved = await db.Funds.AsNoTracking().SingleAsync(f => f.FundId == fund.FundId);
            var expected = await db.Obligations.Where(o => o.FundId == fund.FundId).Select(o => o.ExpectedAmount).ToListAsync();
            var selected = await db.FundMembers.Where(fm => fm.FundId == fund.FundId).Select(fm => fm.GroupMemberId).ToListAsync();
            Assert.Multiple(() =>
            {
                Assert.That(tooLow, Is.InstanceOf<ViewResult>(), "Step 3: amount below what was already paid refused");
                Assert.That(edited, Is.InstanceOf<RedirectToActionResult>(), "Step 3: valid edit saved");
                Assert.That(saved.AmountPerPeriod, Is.EqualTo(600m), "Step 3: new amount per member");
                Assert.That(expected, Is.EqualTo(new[] { 600m }), "Step 3: existing obligation follows the new amount");
                Assert.That(selected, Is.EquivalentTo(new[] { first.GroupMemberId, second.GroupMemberId }),
                    "Step 3: a member with payments stays selected");
                Assert.That(db.ActivityLogs.Count(l => l.Action == "Updated" && l.EntityId == fund.FundId), Is.EqualTo(1), "Step 3: Updated log (refused edit logs nothing)");
            });
        }

        // ---------- Step 4: archiving is refused while a payment waits for approval ----------
        // Step 4 - Arrange
        var waiting = _db.AddContribution(fund, second, 200m, "Waiting for Approval");

        // Step 4 - Act
        var refusedArchive = TestControllers.Dashboard(_db, adminUser);
        await refusedArchive.DeleteSubclass(fund.FundId, "archive");

        // Step 4 - Assert
        using (var db = _db.CreateContext())
        {
            Assert.Multiple(() =>
            {
                Assert.That(refusedArchive.TempData["Error"], Does.Contain("waiting for approval"), "Step 4: message");
                Assert.That(db.Funds.Single(f => f.FundId == fund.FundId).Status, Is.EqualTo("Active"), "Step 4: still Active");
            });
        }

        // ---------- Step 5: archiving keeps all money records; an archived Subclass can't be edited ----------
        // Step 5 - Arrange: the waiting payment is reviewed first.
        await TestControllers.Dashboard(_db, adminUser).RejectContribution(waiting.ContributionId);
        var balanceBefore = LedgerAmounts().Sum();
        int contributionsBefore;
        using (var db = _db.CreateContext())
        {
            contributionsBefore = db.Contributions.Count(c => c.Obligation.FundId == fund.FundId);
        }

        // Step 5 - Act
        var archived = await TestControllers.Dashboard(_db, adminUser).DeleteSubclass(fund.FundId, "archive");
        var editArchived = TestControllers.Dashboard(_db, adminUser);
        await editArchived.EditSubclass(EditForm(fund.FundId, "700", first.GroupMemberId, second.GroupMemberId));

        // Step 5 - Assert
        using (var db = _db.CreateContext())
        {
            var saved = await db.Funds.AsNoTracking().SingleAsync(f => f.FundId == fund.FundId);
            Assert.Multiple(() =>
            {
                Assert.That(archived, Is.InstanceOf<RedirectToActionResult>(), "Step 5: archived");
                Assert.That(saved.Status, Is.EqualTo("Archived"), "Step 5: status Archived");
                Assert.That(db.Contributions.Count(c => c.Obligation.FundId == fund.FundId), Is.EqualTo(contributionsBefore), "Step 5: payments kept");
                Assert.That(LedgerAmounts().Sum(), Is.EqualTo(balanceBefore), "Step 5: group balance unchanged");
                Assert.That(db.ActivityLogs.Count(l => l.Action == "Archived" && l.EntityId == fund.FundId), Is.EqualTo(1), "Step 5: Archived log");
                Assert.That(editArchived.TempData["Error"], Does.Contain("archived, so it can't be edited"), "Step 5: archived Subclass can't be edited");
                Assert.That(saved.AmountPerPeriod, Is.EqualTo(600m), "Step 5: edit of the archived Subclass saved nothing");
            });
        }

        // ---------- Step 6: restoring makes the archived Subclass Active again ----------
        // Step 6 - Act
        var restored = await TestControllers.Dashboard(_db, adminUser).RestoreSubclass(fund.FundId, null);

        // Step 6 - Assert
        using (var db = _db.CreateContext())
        {
            Assert.Multiple(() =>
            {
                Assert.That(restored, Is.InstanceOf<RedirectToActionResult>(), "Step 6: restored");
                Assert.That(db.Funds.Single(f => f.FundId == fund.FundId).Status, Is.EqualTo("Active"), "Step 6: status Active");
                Assert.That(db.ActivityLogs.Count(l => l.Action == "Restored" && l.EntityId == fund.FundId), Is.EqualTo(1), "Step 6: Restored log");
            });
        }

        // ---------- Step 7: permanent delete needs confirmation, then removes only this Subclass's records ----------
        // Step 7 - Arrange: a second Subclass with its own payment must survive.
        var otherFund = _db.AddSubclass(group, amountPerMember: 300m);
        var otherPayment = _db.AddContribution(otherFund, first, 300m, "Approved");

        // Step 7 - Act
        var unconfirmed = TestControllers.Dashboard(_db, adminUser);
        await unconfirmed.DeleteSubclass(fund.FundId, "permanent", confirmPermanent: false);
        int fundsAfterUnconfirmed;
        using (var db = _db.CreateContext())
        {
            fundsAfterUnconfirmed = db.Funds.Count(f => f.FundId == fund.FundId);
        }
        var deleted = await TestControllers.Dashboard(_db, adminUser).DeleteSubclass(fund.FundId, "permanent", confirmPermanent: true);

        // Step 7 - Assert
        using (var db = _db.CreateContext())
        {
            Assert.Multiple(() =>
            {
                Assert.That(unconfirmed.TempData["Error"], Does.StartWith("Confirm that you understand"), "Step 7: confirmation required");
                Assert.That(fundsAfterUnconfirmed, Is.EqualTo(1), "Step 7: nothing removed without confirmation");

                Assert.That(deleted, Is.InstanceOf<RedirectToActionResult>(), "Step 7: deleted");
                Assert.That(db.Funds.Any(f => f.FundId == fund.FundId), Is.False, "Step 7: Subclass removed");
                Assert.That(db.Obligations.Any(o => o.FundId == fund.FundId), Is.False, "Step 7: its obligations removed");
                Assert.That(db.Contributions.Any(c => c.Obligation.FundId == fund.FundId), Is.False, "Step 7: its payments removed");
                Assert.That(db.FundMembers.Any(fm => fm.FundId == fund.FundId), Is.False, "Step 7: its member selection removed");
                Assert.That(db.FinancialTransactions.Any(t => t.FundId == fund.FundId), Is.False, "Step 7: its ledger entries removed");

                Assert.That(db.Funds.Any(f => f.FundId == otherFund.FundId), Is.True, "Step 7: other Subclass kept");
                Assert.That(db.Contributions.Any(c => c.ContributionId == otherPayment.ContributionId), Is.True, "Step 7: other Subclass's payment kept");
                Assert.That(db.FinancialTransactions.Count(t => t.ContributionId == otherPayment.ContributionId), Is.EqualTo(1), "Step 7: other Subclass's ledger entry kept");
                Assert.That(db.ActivityLogs.Count(l => l.Action == "Deleted" && l.EntityType == "Fund" && l.EntityId == fund.FundId), Is.EqualTo(1),
                    "Step 7: the group's history keeps a Deleted line");
            });
        }
    }
}
