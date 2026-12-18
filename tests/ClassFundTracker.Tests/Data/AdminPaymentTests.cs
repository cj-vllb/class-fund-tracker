using System.Globalization;
using ClassFundTracker.Models;
using ClassFundTracker.Services;
using ClassFundTracker.Tests.Infrastructure;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Tests.Data;

// TC08 Admin Payment Recording.
// Money an admin receives in person ("Record Payment"): saved as an already Approved contribution with its Income
// ledger row, activity log and a notification to the member, never more than the member owes (waiting
// submissions count too). (Members and other groups' IDs being refused is part of TC11.)
[TestFixture]
public class AdminPaymentTests
{
    private TestDatabase _db = null!;

    [SetUp]
    public void SetUp() => _db = new TestDatabase();

    [TearDown]
    public void TearDown() => _db.Dispose();

    [Test]
    public async Task TC08_AdminPaymentRecording()
    {
        // Arrange
        var owner = _db.AddUser("Olivia Owner");
        var memberUser = _db.AddUser("Mark Member");
        var group = _db.AddGroup(owner);
        var member = _db.AddMember(group, memberUser);
        var fund = _db.AddSubclass(group, amountPerMember: 500m);

        Task<IActionResult> Record(GroupMember target, string amount) =>
            TestControllers.Dashboard(_db, owner).RecordPayment(new RecordPaymentViewModel
            {
                FundId = fund.FundId,
                GroupMemberId = target.GroupMemberId,
                Amount = amount,
                PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Reference = "Cash, handed over in class"
            });

        // ---------- Step 1: a recorded payment is saved Approved with its Income entry, log and notification ----------
        // Step 1 - Act
        var recorded = await Record(member, "350");

        // Step 1 - Assert
        Assert.That(recorded, Is.InstanceOf<RedirectToActionResult>(), "Step 1 (precondition): payment recorded");

        using (var db = _db.CreateContext())
        {
            var contribution = await db.Contributions.Include(c => c.Obligation).SingleAsync();
            var income = await db.FinancialTransactions.SingleAsync();
            Assert.Multiple(() =>
            {
                Assert.That(contribution.Status, Is.EqualTo("Approved"), "Step 1: saved already approved");
                Assert.That(contribution.Amount, Is.EqualTo(350m), "Step 1: amount");
                Assert.That(contribution.ReviewedById, Is.EqualTo(owner.Id), "Step 1: the admin is the reviewer");
                Assert.That(contribution.Obligation.GroupMemberId, Is.EqualTo(member.GroupMemberId), "Step 1: for the chosen member");
                Assert.That(income.Type, Is.EqualTo("Income"), "Step 1: ledger type");
                Assert.That(income.Amount, Is.EqualTo(350m), "Step 1: ledger amount");
                Assert.That(income.ContributionId, Is.EqualTo(contribution.ContributionId), "Step 1: ledger linked to contribution");
                Assert.That(db.ActivityLogs.Count(l => l.Action == "Recorded" && l.EntityType == "Contribution"), Is.EqualTo(1), "Step 1: activity log");
                Assert.That(db.Notifications.Count(n => n.UserId == memberUser.Id && n.Type == NotificationTypes.PaymentRecorded), Is.EqualTo(1), "Step 1: member notified");
            });
        }

        // ---------- Step 2: no recording when a waiting submission already covers the balance ----------
        // Step 2 - Arrange (the member already submitted the full 500; recording again would count it twice)
        var second = _db.AddMember(group, _db.AddUser("Nina Member"));
        _db.AddContribution(fund, second, 500m, "Waiting for Approval");

        // Step 2 - Act
        var refused = await Record(second, "100");

        // Step 2 - Assert
        using (var db = _db.CreateContext())
        {
            Assert.Multiple(() =>
            {
                Assert.That(refused, Is.InstanceOf<ViewResult>(), "Step 2: form shown again with the error");
                Assert.That(db.Contributions.Count(c => c.Obligation.GroupMemberId == second.GroupMemberId), Is.EqualTo(1), "Step 2: no contribution added");
                Assert.That(db.FinancialTransactions.Count(), Is.EqualTo(1), "Step 2: only step 1's ledger entry");
            });
        }
    }
}
