using System.Globalization;
using ClassFundTracker.Models;
using ClassFundTracker.Services;
using ClassFundTracker.Tests.Infrastructure;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Tests.Data;

// TC06 Contribution Submission.
// A member submits their own payment (DashboardController.AddContribution). It waits for approval and is not
// money yet: no ledger row. Approved + waiting payments may never exceed what the member owes, and only an
// Active Subclass the member is involved in takes payments.
[TestFixture]
public class ContributionSubmissionTests
{
    private TestDatabase _db = null!;

    [SetUp]
    public void SetUp() => _db = new TestDatabase();

    [TearDown]
    public void TearDown() => _db.Dispose();

    [Test]
    public async Task TC06_ContributionSubmission()
    {
        // Arrange
        var owner = _db.AddUser("Olivia Owner");
        var memberUser = _db.AddUser("Mark Member");
        var group = _db.AddGroup(owner);
        var member = _db.AddMember(group, memberUser);
        var other = _db.AddMember(group, _db.AddUser("Nina Other"));
        var fund = _db.AddSubclass(group, amountPerMember: 500m);

        Task<IActionResult> Submit(Fund target, string amount) =>
            TestControllers.Dashboard(_db, memberUser).AddContribution(new AddContributionViewModel
            {
                FundId = target.FundId,
                Amount = amount,
                PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Reference = "GCash 1234"
            });

        // ---------- Step 1: a valid partial payment waits for approval, with no ledger entry ----------
        // Step 1 - Act
        var first = await Submit(fund, "200.50");

        // Step 1 - Assert
        Assert.That(first, Is.InstanceOf<RedirectToActionResult>(), "Step 1 (precondition): valid payment accepted");

        using (var db = _db.CreateContext())
        {
            var obligation = await db.Obligations.Include(o => o.Contributions).SingleAsync();
            var contribution = obligation.Contributions.Single();
            var notified = await db.Notifications.Select(n => new { n.UserId, n.Type }).ToListAsync();

            Assert.Multiple(() =>
            {
                // The obligation is created lazily on the first payment, at the Subclass amount.
                Assert.That(obligation.GroupMemberId, Is.EqualTo(member.GroupMemberId), "Step 1: obligation member");
                Assert.That(obligation.ExpectedAmount, Is.EqualTo(500m), "Step 1: obligation expected amount");
                Assert.That(contribution.Status, Is.EqualTo("Waiting for Approval"), "Step 1: status");
                Assert.That(contribution.Amount, Is.EqualTo(200.50m), "Step 1: amount");
                Assert.That(contribution.SubmittedById, Is.EqualTo(memberUser.Id), "Step 1: submitted by");
                Assert.That(contribution.ReviewedById, Is.Null, "Step 1: not reviewed");
                Assert.That(db.FinancialTransactions.Count(), Is.Zero, "Step 1: not money until approved, no ledger entry");
                Assert.That(db.ActivityLogs.Count(l => l.Action == "Submitted" && l.UserId == memberUser.Id), Is.EqualTo(1), "Step 1: activity log");
                // Only the Owner (a manager) is told; the submitter is not notified about their own payment.
                Assert.That(notified.Select(n => n.UserId), Is.EqualTo(new[] { owner.Id }), "Step 1: notified users");
                Assert.That(notified.Select(n => n.Type), Is.All.EqualTo(NotificationTypes.ContributionSubmitted), "Step 1: notification type");
            });
        }

        // ---------- Step 2: 299.50 is left (500 - 200.50 waiting); paying more is refused, nothing saved ----------
        // Step 2 - Act
        var tooMuch = await Submit(fund, "350");

        // Step 2 - Assert
        using (var db = _db.CreateContext())
        {
            Assert.Multiple(() =>
            {
                Assert.That(tooMuch, Is.InstanceOf<ViewResult>(), "Step 2: over-payment shows the form again");
                Assert.That(db.Contributions.Count(), Is.EqualTo(1), "Step 2: no contribution added");
                Assert.That(db.ActivityLogs.Count(), Is.EqualTo(1), "Step 2: no activity log added");
                Assert.That(db.Notifications.Count(), Is.EqualTo(1), "Step 2: no notification added");
            });
        }

        // ---------- Step 3: exactly the remaining balance is accepted, reusing the same obligation ----------
        // Step 3 - Act
        var exact = await Submit(fund, "299.50");

        // Step 3 - Assert
        using (var db = _db.CreateContext())
        {
            // Decimals are compared in memory: SQLite stores them as text (see README).
            var waiting = await db.Contributions.Where(c => c.Status == "Waiting for Approval").Select(c => c.Amount).ToListAsync();
            Assert.Multiple(() =>
            {
                Assert.That(exact, Is.InstanceOf<RedirectToActionResult>(), "Step 3: exact remainder accepted");
                Assert.That(waiting, Is.EquivalentTo(new[] { 200.50m, 299.50m }), "Step 3: both payments waiting");
                Assert.That(db.Obligations.Count(), Is.EqualTo(1), "Step 3: obligation reused, never duplicated");
            });
        }

        // ---------- Step 4: Closed, Archived and not-selected Subclasses refuse payments ----------
        // Step 4 - Arrange
        var closed = _db.AddSubclass(group, amountPerMember: 500m, status: "Closed");
        var archived = _db.AddSubclass(group, amountPerMember: 500m, status: "Archived");
        var notSelected = _db.AddSubclass(group, amountPerMember: 500m, involvedMembers: new[] { other });

        // Step 4 - Act
        var closedResult = await Submit(closed, "100");
        var archivedResult = await Submit(archived, "100");
        var notSelectedResult = await Submit(notSelected, "100");

        // Step 4 - Assert
        using (var db = _db.CreateContext())
        {
            Assert.Multiple(() =>
            {
                Assert.That(closedResult, Is.InstanceOf<ViewResult>(), "Step 4: Closed Subclass refuses");
                Assert.That(archivedResult, Is.InstanceOf<ViewResult>(), "Step 4: Archived Subclass refuses");
                Assert.That(notSelectedResult, Is.InstanceOf<ViewResult>(), "Step 4: member not selected refuses");
                Assert.That(db.Contributions.Count(), Is.EqualTo(2), "Step 4: no contribution added");
                Assert.That(db.Obligations.Count(), Is.EqualTo(1), "Step 4: no obligation added");
            });
        }
    }
}
