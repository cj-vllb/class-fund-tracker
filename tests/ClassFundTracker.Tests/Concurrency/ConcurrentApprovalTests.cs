using ClassFundTracker.Controllers;
using ClassFundTracker.Services;
using ClassFundTracker.Tests.Infrastructure;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Tests.Concurrency;

// TC18 Concurrent Payment Approval (SQL Server LocalDB).
// DashboardController.ApproveContribution checks the payment before its transaction, then takes the Subclass row
// lock, checks the balance again on the latest committed data and changes the status only with a conditional
// UPDATE (from "Waiting for Approval"). These steps make several reviews overlap and verify that a payment becomes
// income at most once, never after a rejection, and never beyond what the member owes. (The sequential "approve
// again" case only reaches the early check and is TC07.)
[TestFixture]
public class ConcurrentApprovalTests
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(60);

    private SqlServerTestDatabase? _db;

    [SetUp]
    public void SetUp() => _db = SqlServerTestDatabase.Create();

    [TearDown]
    public void TearDown() => _db?.Dispose();

    // Starts the given reviews in parallel, waits until every one of them is queued behind the held Subclass
    // lock, runs `whileQueued` (if any) and only then releases the lock.
    private async Task<IActionResult[]> RunQueuedAsync(int fundId, IReadOnlyList<Func<Task<IActionResult>>> actions,
        Func<Task>? whileQueued = null)
    {
        await using var holder = await FundLockHolder.AcquireAsync(_db!, fundId);
        var requests = actions.Select(a => Task.Run(a)).ToArray();

        await holder.WaitUntilQueuedAsync(requests.Length, requests, Deadline);
        if (whileQueued != null)
        {
            await whileQueued();
        }

        await holder.ReleaseAsync();
        return await Task.WhenAll(requests).WaitAsync(Deadline);
    }

    private static string? Message(Controller controller, string key) => controller.TempData[key] as string;

    [Test]
    public async Task TC18_ConcurrentPaymentApproval()
    {
        // Arrange
        var db = _db!;
        var owner = db.AddUser("Olivia Owner");
        var adminUser = db.AddUser("Adam Admin");
        var firstUser = db.AddUser("Mark Member");
        var secondUser = db.AddUser("Nina Member");
        var legacyUser = db.AddUser("Leo Legacy");
        var group = db.AddGroup(owner);
        db.AddMember(group, adminUser, GroupRoles.Admin);
        var first = db.AddMember(group, firstUser);
        var second = db.AddMember(group, secondUser);
        var legacy = db.AddMember(group, legacyUser);
        var fund = db.AddSubclass(group, amountPerMember: 500m);

        // ---------- Step 1: four simultaneous approvals of the same payment; exactly one succeeds ----------
        // Step 1 - Arrange: 200 of 500. After one approval, 200 + 200 still fits into 500, so only the conditional
        // UPDATE can stop a second approval.
        var payment = db.AddWaitingContribution(fund, first, 200m, expectedAmount: 500m);
        var reviewers = new[] { owner, adminUser, owner, adminUser }
            .Select(u => TestControllers.Dashboard(db.CreateContext, u)).ToList();

        // Step 1 - Act
        await RunQueuedAsync(fund.FundId,
            reviewers.Select(c => (Func<Task<IActionResult>>)(() => c.ApproveContribution(payment.ContributionId))).ToList());

        // Step 1 - Assert
        using (var read = db.CreateContext())
        {
            var saved = await read.Contributions.AsNoTracking().SingleAsync(c => c.ContributionId == payment.ContributionId);
            var income = await read.FinancialTransactions.AsNoTracking().Where(t => t.ContributionId == payment.ContributionId).ToListAsync();
            Assert.Multiple(() =>
            {
                Assert.That(reviewers.Count(c => Message(c, "Success") != null), Is.EqualTo(1), "Step 1: exactly one approval succeeds");
                Assert.That(reviewers.Where(c => Message(c, "Success") == null).Select(c => Message(c, "Error")),
                    Is.All.EqualTo("This contribution was already reviewed."), "Step 1: the other three are told it was already reviewed");
                Assert.That(saved.Status, Is.EqualTo("Approved"), "Step 1: payment Approved");
                Assert.That(income, Has.Count.EqualTo(1), "Step 1: exactly ONE Income entry, no duplicate");
                Assert.That(income.SingleOrDefault()?.Amount, Is.EqualTo(200m), "Step 1: income equals the payment");
                Assert.That(income.SingleOrDefault()?.Type, Is.EqualTo("Income"), "Step 1: entry type Income");
                Assert.That(read.ActivityLogs.Count(l => l.Action == "Approved" && l.EntityId == payment.ContributionId), Is.EqualTo(1),
                    "Step 1: exactly one Approved log");
                Assert.That(read.Notifications.Count(n => n.UserId == firstUser.Id && n.Type == NotificationTypes.ContributionApproved), Is.EqualTo(1),
                    "Step 1: the member is notified once");
            });
        }

        // ---------- Step 2: an approval queued behind a rejection does not succeed ----------
        // Step 2 - Arrange: rejecting takes no Subclass lock, so it completes while the approval waits at the lock.
        var rejectedPayment = db.AddWaitingContribution(fund, second, 100m, expectedAmount: 500m);
        var approver = TestControllers.Dashboard(db.CreateContext, owner);
        var rejecter = TestControllers.Dashboard(db.CreateContext, adminUser);
        IActionResult? rejectResult = null;

        // Step 2 - Act
        await RunQueuedAsync(fund.FundId,
            new Func<Task<IActionResult>>[] { () => approver.ApproveContribution(rejectedPayment.ContributionId) },
            whileQueued: async () => rejectResult = await rejecter.RejectContribution(rejectedPayment.ContributionId));

        // Step 2 - Assert
        using (var read = db.CreateContext())
        {
            var saved = await read.Contributions.AsNoTracking().SingleAsync(c => c.ContributionId == rejectedPayment.ContributionId);
            Assert.Multiple(() =>
            {
                Assert.That(rejectResult, Is.InstanceOf<RedirectToActionResult>(), "Step 2: rejection completed");
                Assert.That(Message(rejecter, "Success"), Is.Not.Null, "Step 2: rejection reported success");
                Assert.That(Message(approver, "Success"), Is.Null, "Step 2: the queued approval does not succeed");
                Assert.That(Message(approver, "Error"), Is.EqualTo("This contribution was already reviewed."), "Step 2: approval told it was already reviewed");
                Assert.That(saved.Status, Is.EqualTo("Rejected"), "Step 2: payment stays Rejected");
                Assert.That(read.FinancialTransactions.Count(t => t.ContributionId == rejectedPayment.ContributionId), Is.Zero,
                    "Step 2: a rejected payment never becomes income");
                Assert.That(read.ActivityLogs.Count(l => l.Action == "Approved" && l.EntityId == rejectedPayment.ContributionId), Is.Zero,
                    "Step 2: no Approved log");
                Assert.That(read.ActivityLogs.Count(l => l.Action == "Rejected" && l.EntityId == rejectedPayment.ContributionId), Is.EqualTo(1),
                    "Step 2: one Rejected log");
            });
        }

        // ---------- Step 3: two legacy waiting payments that together exceed the amount owed ----------
        // Step 3 - Arrange: LEGACY / INCONSISTENT DATA, seeded directly into the database. Two waiting payments of
        // 300 against a 500 obligation can't be created through the current application (submission and Record
        // Payment refuse waiting + approved above what is owed); such rows can only come from older data. They are
        // the only way to reach the over-payment re-check that ApproveContribution makes under the Subclass lock.
        var legacyA = db.AddWaitingContribution(fund, legacy, 300m, expectedAmount: 500m);
        var legacyB = db.AddWaitingContribution(fund, legacy, 300m, expectedAmount: 500m);
        var legacyApprovers = new[]
        {
            (Controller: TestControllers.Dashboard(db.CreateContext, owner), Id: legacyA.ContributionId),
            (Controller: TestControllers.Dashboard(db.CreateContext, adminUser), Id: legacyB.ContributionId)
        };
        var overMessage = $"Approving {DashboardFormat.Money(300m)} would go over the amount to pay "
                          + $"({DashboardFormat.Money(500m)}, already approved {DashboardFormat.Money(300m)}). Reject it instead.";

        // Step 3 - Act: both pass the early check (nothing approved yet) and queue at the lock.
        await RunQueuedAsync(fund.FundId,
            legacyApprovers.Select(a => (Func<Task<IActionResult>>)(() => a.Controller.ApproveContribution(a.Id))).ToList());

        // Step 3 - Assert
        using (var read = db.CreateContext())
        {
            var legacyIds = new[] { legacyA.ContributionId, legacyB.ContributionId };
            var rows = await read.Contributions.AsNoTracking().Where(c => legacyIds.Contains(c.ContributionId)).ToListAsync();
            var income = await read.FinancialTransactions.AsNoTracking()
                .Where(t => t.ContributionId != null && legacyIds.Contains(t.ContributionId.Value)).ToListAsync();
            var approvedRow = rows.SingleOrDefault(c => c.Status == "Approved");
            Assert.Multiple(() =>
            {
                Assert.That(legacyApprovers.Count(a => Message(a.Controller, "Success") != null), Is.EqualTo(1), "Step 3: only one approval succeeds");
                Assert.That(legacyApprovers.Where(a => Message(a.Controller, "Success") == null).Select(a => Message(a.Controller, "Error")),
                    Is.EqualTo(new[] { overMessage }), "Step 3: the other is refused because it would exceed what is owed");
                Assert.That(rows.Count(c => c.Status == "Approved"), Is.EqualTo(1), "Step 3: one payment Approved");
                Assert.That(rows.Count(c => c.Status == "Waiting for Approval"), Is.EqualTo(1), "Step 3: the other still waits (to be rejected)");
                Assert.That(rows.Where(c => c.Status == "Approved").Sum(c => c.Amount), Is.LessThanOrEqualTo(500m),
                    "Step 3: approved total never exceeds the 500 owed");
                Assert.That(income, Has.Count.EqualTo(1), "Step 3: exactly one Income entry");
                Assert.That(income.SingleOrDefault()?.ContributionId, Is.EqualTo(approvedRow?.ContributionId), "Step 3: the entry belongs to the approved payment");
            });
        }

        // ---------- Every step: the ledger matches the approved payments exactly ----------
        using (var read = db.CreateContext())
        {
            var contributions = await read.Contributions.AsNoTracking().Where(c => c.Obligation.FundId == fund.FundId).ToListAsync();
            var ledger = await read.FinancialTransactions.AsNoTracking().Where(t => t.GroupId == group.GroupId).ToListAsync();
            Assert.Multiple(() =>
            {
                foreach (var c in contributions)
                {
                    Assert.That(ledger.Count(t => t.ContributionId == c.ContributionId), Is.EqualTo(c.Status == "Approved" ? 1 : 0),
                        $"Final: contribution {c.ContributionId} ({c.Status}) has an Income entry exactly when it is Approved");
                }
                Assert.That(ledger.Sum(t => t.Type == "Income" ? t.Amount : -t.Amount),
                    Is.EqualTo(contributions.Where(c => c.Status == "Approved").Sum(c => c.Amount)),
                    "Final: group balance = approved payments (200 + 300)");
            });
        }
    }
}
