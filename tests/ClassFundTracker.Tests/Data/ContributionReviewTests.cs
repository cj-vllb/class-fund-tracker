using System.Globalization;
using ClassFundTracker.Models;
using ClassFundTracker.Services;
using ClassFundTracker.Tests.Infrastructure;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Tests.Data;

// TC07 Contribution Approval and Rejection.
// An admin reviews a submitted payment (ApproveContribution / RejectContribution). Approving is what turns a
// submission into collected money: one Income ledger row linked to the contribution, an activity log row and
// notifications, all together. Rejecting creates no money. A contribution is reviewed only once.
// (Members being refused review rights is part of TC11.)
[TestFixture]
public class ContributionReviewTests
{
    private TestDatabase _db = null!;

    [SetUp]
    public void SetUp() => _db = new TestDatabase();

    [TearDown]
    public void TearDown() => _db.Dispose();

    [Test]
    public async Task TC07_ContributionApprovalAndRejection()
    {
        // Arrange (each step uses its own member, so their balances don't affect each other)
        var owner = _db.AddUser("Olivia Owner");
        var adminUser = _db.AddUser("Adam Admin");
        var group = _db.AddGroup(owner);
        _db.AddMember(group, adminUser, GroupRoles.Admin);
        var fund = _db.AddSubclass(group, amountPerMember: 500m);

        // ---------- Step 1: approval creates exactly one linked Income entry, a log and notifications ----------
        // Step 1 - Arrange
        var payerUser = _db.AddUser("Mark Member");
        var payer = _db.AddMember(group, payerUser);
        var submitted = _db.AddContribution(fund, payer, 300m, "Waiting for Approval");

        // Step 1 - Act
        var approve = await TestControllers.Dashboard(_db, adminUser).ApproveContribution(submitted.ContributionId);

        // Step 1 - Assert
        Assert.That(approve, Is.InstanceOf<RedirectToActionResult>(), "Step 1 (precondition): approved");

        using (var db = _db.CreateContext())
        {
            var contribution = await db.Contributions.SingleAsync(c => c.ContributionId == submitted.ContributionId);
            var income = await db.FinancialTransactions.SingleAsync();
            var notified = await db.Notifications.Where(n => n.Type == NotificationTypes.ContributionApproved)
                .Select(n => n.UserId).ToListAsync();

            Assert.Multiple(() =>
            {
                Assert.That(contribution.Status, Is.EqualTo("Approved"), "Step 1: status");
                Assert.That(contribution.ReviewedById, Is.EqualTo(adminUser.Id), "Step 1: reviewed by");
                Assert.That(contribution.ReviewedAt, Is.Not.Null, "Step 1: reviewed at");
                Assert.That(income.Type, Is.EqualTo("Income"), "Step 1: ledger type");
                Assert.That(income.Amount, Is.EqualTo(300m), "Step 1: ledger amount");
                Assert.That(income.ContributionId, Is.EqualTo(submitted.ContributionId), "Step 1: ledger linked to contribution");
                Assert.That(income.GroupId, Is.EqualTo(group.GroupId), "Step 1: ledger group");
                Assert.That(income.FundId, Is.EqualTo(fund.FundId), "Step 1: ledger Subclass");
                Assert.That(income.TransactionDate, Is.EqualTo(submitted.PaymentDate), "Step 1: ledger date = payment date");
                Assert.That(income.RecordedById, Is.EqualTo(adminUser.Id), "Step 1: ledger recorded by");
                Assert.That(db.ActivityLogs.Count(l => l.Action == "Approved" && l.EntityId == submitted.ContributionId), Is.EqualTo(1), "Step 1: activity log");
                // The payer and the Owner hear about it; the reviewing admin does not notify themselves.
                Assert.That(notified, Is.EquivalentTo(new[] { payerUser.Id, owner.Id }), "Step 1: notified users");
            });
        }

        // ---------- Step 2: approving the same contribution again records nothing more ----------
        // Step 2 - Act
        var again = TestControllers.Dashboard(_db, owner);
        await again.ApproveContribution(submitted.ContributionId);

        // Step 2 - Assert
        using (var db = _db.CreateContext())
        {
            Assert.Multiple(() =>
            {
                Assert.That(again.TempData["Error"], Is.EqualTo("This contribution was already reviewed."), "Step 2: message");
                Assert.That(db.FinancialTransactions.Count(), Is.EqualTo(1), "Step 2: still one ledger entry");
                Assert.That(db.ActivityLogs.Count(l => l.Action == "Approved"), Is.EqualTo(1), "Step 2: still one approval log");
            });
        }

        // ---------- Step 3: rejecting the already approved contribution leaves the money in place ----------
        // Step 3 - Act
        var lateReject = TestControllers.Dashboard(_db, adminUser);
        await lateReject.RejectContribution(submitted.ContributionId);

        // Step 3 - Assert
        using (var db = _db.CreateContext())
        {
            Assert.Multiple(() =>
            {
                Assert.That(lateReject.TempData["Error"], Is.EqualTo("This contribution was already reviewed."), "Step 3: message");
                Assert.That(db.Contributions.Single(c => c.ContributionId == submitted.ContributionId).Status, Is.EqualTo("Approved"), "Step 3: still approved");
                Assert.That(db.FinancialTransactions.Count(), Is.EqualTo(1), "Step 3: still one ledger entry");
            });
        }

        // ---------- Step 4: approval is refused when it would collect more than the member owes ----------
        // Step 4 - Arrange (400 of 500 approved; a 200 submission can exist when the amount owed was lowered
        // after it was submitted)
        var second = _db.AddMember(group, _db.AddUser("Nina Member"));
        _db.AddContribution(fund, second, 400m, "Approved");
        var tooMuch = _db.AddContribution(fund, second, 200m, "Waiting for Approval");

        // Step 4 - Act
        var overController = TestControllers.Dashboard(_db, adminUser);
        await overController.ApproveContribution(tooMuch.ContributionId);

        // Step 4 - Assert
        using (var db = _db.CreateContext())
        {
            Assert.Multiple(() =>
            {
                Assert.That(overController.TempData["Error"], Does.StartWith("Approving"), "Step 4: over-payment message");
                Assert.That(db.Contributions.Single(c => c.ContributionId == tooMuch.ContributionId).Status, Is.EqualTo("Waiting for Approval"), "Step 4: still waiting");
                Assert.That(db.FinancialTransactions.Count(t => t.ContributionId == tooMuch.ContributionId), Is.Zero, "Step 4: no ledger entry");
            });
        }

        // ---------- Step 5: a payment in an archived Subclass can't be approved ----------
        // Step 5 - Arrange
        var archivedFund = _db.AddSubclass(group, amountPerMember: 500m);
        var inArchived = _db.AddContribution(archivedFund, _db.AddMember(group, _db.AddUser("Carl Member")), 300m, "Waiting for Approval");
        using (var setup = _db.CreateContext())
        {
            await setup.Funds.Where(f => f.FundId == archivedFund.FundId)
                .ExecuteUpdateAsync(s => s.SetProperty(f => f.Status, "Archived"));
        }

        // Step 5 - Act
        await TestControllers.Dashboard(_db, adminUser).ApproveContribution(inArchived.ContributionId);

        // Step 5 - Assert
        using (var db = _db.CreateContext())
        {
            Assert.Multiple(() =>
            {
                Assert.That(db.Contributions.Single(c => c.ContributionId == inArchived.ContributionId).Status, Is.EqualTo("Waiting for Approval"), "Step 5: still waiting");
                Assert.That(db.FinancialTransactions.Count(t => t.ContributionId == inArchived.ContributionId), Is.Zero, "Step 5: no ledger entry");
            });
        }

        // ---------- Step 6: rejecting creates no money and notifies the member ----------
        // Step 6 - Arrange
        var rejectedUser = _db.AddUser("Rita Member");
        var rejectedMember = _db.AddMember(group, rejectedUser);
        var toReject = _db.AddContribution(fund, rejectedMember, 500m, "Waiting for Approval");

        // Step 6 - Act
        await TestControllers.Dashboard(_db, adminUser).RejectContribution(toReject.ContributionId);

        // Step 6 - Assert
        using (var db = _db.CreateContext())
        {
            var rejected = await db.Contributions.SingleAsync(c => c.ContributionId == toReject.ContributionId);
            Assert.Multiple(() =>
            {
                Assert.That(rejected.Status, Is.EqualTo("Rejected"), "Step 6: status");
                Assert.That(rejected.ReviewedById, Is.EqualTo(adminUser.Id), "Step 6: reviewed by");
                Assert.That(db.FinancialTransactions.Count(t => t.ContributionId == toReject.ContributionId), Is.Zero, "Step 6: no ledger entry");
                Assert.That(db.ActivityLogs.Count(l => l.Action == "Rejected" && l.EntityId == toReject.ContributionId), Is.EqualTo(1), "Step 6: activity log");
                Assert.That(db.Notifications.Count(n => n.UserId == rejectedUser.Id && n.Type == NotificationTypes.ContributionRejected), Is.EqualTo(1), "Step 6: member notified");
            });
        }

        // ---------- Step 7: the rejected payment frees the balance, so the full amount can be submitted again ----------
        // Step 7 - Act
        var resubmit = await TestControllers.Dashboard(_db, rejectedUser).AddContribution(new AddContributionViewModel
        {
            FundId = fund.FundId,
            Amount = "500",
            PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        });

        // Step 7 - Assert
        Assert.That(resubmit, Is.InstanceOf<RedirectToActionResult>(), "Step 7: full amount can be submitted again");
    }
}
