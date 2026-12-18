using System.Globalization;
using ClassFundTracker.Models;
using ClassFundTracker.Tests.Infrastructure;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Tests.Data;

// TC11 Group Access and Authorization.
// Admin actions are authorized by the role stored in the database (403 for Members, whatever the view cookie
// says). Every group-scoped action answers 404 to anyone without an ACTIVE membership of a group that is not in
// Trash, and IDs from other groups are refused, so other groups are never confirmed to exist or changed.
[TestFixture]
public class GroupAccessTests
{
    private TestDatabase _db = null!;

    [SetUp]
    public void SetUp() => _db = new TestDatabase();

    [TearDown]
    public void TearDown() => _db.Dispose();

    private static string Yesterday() =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static bool IsForbidden(IActionResult result) => result is StatusCodeResult { StatusCode: 403 };

    // The results of the five group-scoped money actions, tried by one user (see TryAllMoneyActions).
    private sealed record MoneyActionResults(
        IActionResult Submit, IActionResult Approve, IActionResult Record, IActionResult Ledger, IActionResult Summary);

    [Test]
    public async Task TC11_GroupAccessAndAuthorization()
    {
        // Arrange
        var owner = _db.AddUser("Olivia Owner");
        var memberUser = _db.AddUser("Mark Member");
        var group = _db.AddGroup(owner);
        var member = _db.AddMember(group, memberUser);
        var payer = _db.AddMember(group, _db.AddUser("Nina Member"));
        var fund = _db.AddSubclass(group, amountPerMember: 500m);
        var waiting = _db.AddContribution(fund, payer, 200m, "Waiting for Approval");

        var otherOwner = _db.AddUser("Oscar Other");
        var otherGroup = _db.AddGroup(otherOwner, "BSCS 1-B");
        var outsider = _db.AddMember(otherGroup, _db.AddUser("Paula Outsider"));

        RecordPaymentViewModel RecordForm(GroupMember target) => new()
        {
            FundId = fund.FundId, GroupMemberId = target.GroupMemberId, Amount = "100", PaymentDate = Yesterday()
        };

        AddTransactionViewModel LedgerForm() => new()
        {
            GroupId = group.GroupId, Type = "Income", Amount = "100", Payer = "other", PaidByName = "Someone",
            Description = "Should not be saved", Date = Yesterday()
        };

        // Performs the five group-scoped money actions as one user and returns the results (Act only).
        async Task<MoneyActionResults> TryAllMoneyActions(ApplicationUser user) => new(
            Submit: await TestControllers.Dashboard(_db, user).AddContribution(new AddContributionViewModel
            {
                FundId = fund.FundId, Amount = "100", PaymentDate = Yesterday()
            }),
            Approve: await TestControllers.Dashboard(_db, user).ApproveContribution(waiting.ContributionId),
            Record: await TestControllers.Dashboard(_db, user).RecordPayment(RecordForm(payer)),
            Ledger: await TestControllers.Dashboard(_db, user).AddTransaction(LedgerForm()),
            Summary: await TestControllers.Dashboard(_db, user).SummaryData(group.GroupId, "year", null, null));

        // ---------- Step 1: a Member gets 403 on every admin action, also with the Admin view cookie set ----------
        // Step 1 - Arrange (the cookie is a display choice from the browser and must never grant anything)
        var adminCookie = new Dictionary<string, string> { [DashboardViewMode.CookieName(group.GroupId)] = DashboardViewMode.Admin };

        // Step 1 - Act
        var memberApprove = await TestControllers.Dashboard(_db, memberUser).ApproveContribution(waiting.ContributionId);
        var memberApproveWithCookie = await TestControllers.Dashboard(_db, memberUser, adminCookie).ApproveContribution(waiting.ContributionId);
        var memberReject = await TestControllers.Dashboard(_db, memberUser).RejectContribution(waiting.ContributionId);
        var memberRecord = await TestControllers.Dashboard(_db, memberUser).RecordPayment(RecordForm(member));
        var memberLedger = await TestControllers.Dashboard(_db, memberUser).AddTransaction(LedgerForm());

        // Step 1 - Assert
        Assert.Multiple(() =>
        {
            Assert.That(IsForbidden(memberApprove), Is.True, "Step 1: Member approve -> 403");
            Assert.That(IsForbidden(memberApproveWithCookie), Is.True, "Step 1: Member with Admin view cookie approve -> 403");
            Assert.That(IsForbidden(memberReject), Is.True, "Step 1: Member reject -> 403");
            Assert.That(IsForbidden(memberRecord), Is.True, "Step 1: Member record payment -> 403");
            Assert.That(IsForbidden(memberLedger), Is.True, "Step 1: Member ledger entry -> 403");
        });

        // ---------- Step 2: the Owner of another group gets 404 on this group's contribution ----------
        // Step 2 - Act
        var foreignApprove = await TestControllers.Dashboard(_db, otherOwner).ApproveContribution(waiting.ContributionId);
        var foreignReject = await TestControllers.Dashboard(_db, otherOwner).RejectContribution(waiting.ContributionId);

        // Step 2 - Assert
        Assert.Multiple(() =>
        {
            Assert.That(foreignApprove, Is.InstanceOf<NotFoundResult>(), "Step 2: other group's Owner approve -> 404");
            Assert.That(foreignReject, Is.InstanceOf<NotFoundResult>(), "Step 2: other group's Owner reject -> 404");
        });

        // ---------- Step 3: this group's Owner can't record a payment for another group's member ----------
        // Step 3 - Act
        var foreignMember = await TestControllers.Dashboard(_db, owner).RecordPayment(RecordForm(outsider));

        // Step 3 - Assert
        Assert.That(foreignMember, Is.InstanceOf<NotFoundResult>(), "Step 3: member of another group -> 404");

        // ---------- Step 4: a user who never joined gets 404 on every money action and the summary ----------
        // Step 4 - Arrange
        var stranger = _db.AddUser("Stranger");

        // Step 4 - Act
        var strangerResults = await TryAllMoneyActions(stranger);

        // Step 4 - Assert
        Assert.Multiple(() =>
        {
            Assert.That(strangerResults.Submit, Is.InstanceOf<NotFoundResult>(), "Step 4: never joined, AddContribution -> 404");
            Assert.That(strangerResults.Approve, Is.InstanceOf<NotFoundResult>(), "Step 4: never joined, ApproveContribution -> 404");
            Assert.That(strangerResults.Record, Is.InstanceOf<NotFoundResult>(), "Step 4: never joined, RecordPayment -> 404");
            Assert.That(strangerResults.Ledger, Is.InstanceOf<NotFoundResult>(), "Step 4: never joined, AddTransaction -> 404");
            Assert.That(strangerResults.Summary, Is.InstanceOf<NotFoundResult>(), "Step 4: never joined, SummaryData -> 404");
        });

        // ---------- Step 5: a removed Admin gets 404 (a stored role grants nothing once inactive) ----------
        // Step 5 - Arrange
        var formerAdmin = _db.AddUser("Former Admin");
        _db.AddMember(group, formerAdmin, GroupRoles.Admin, isActive: false);

        // Step 5 - Act
        var formerResults = await TryAllMoneyActions(formerAdmin);

        // Step 5 - Assert
        Assert.Multiple(() =>
        {
            Assert.That(formerResults.Submit, Is.InstanceOf<NotFoundResult>(), "Step 5: removed Admin, AddContribution -> 404");
            Assert.That(formerResults.Approve, Is.InstanceOf<NotFoundResult>(), "Step 5: removed Admin, ApproveContribution -> 404");
            Assert.That(formerResults.Record, Is.InstanceOf<NotFoundResult>(), "Step 5: removed Admin, RecordPayment -> 404");
            Assert.That(formerResults.Ledger, Is.InstanceOf<NotFoundResult>(), "Step 5: removed Admin, AddTransaction -> 404");
            Assert.That(formerResults.Summary, Is.InstanceOf<NotFoundResult>(), "Step 5: removed Admin, SummaryData -> 404");
        });

        // ---------- Step 6: the group's own Owner gets 404 once the group is in Trash ----------
        // Step 6 - Arrange
        using (var setup = _db.CreateContext())
        {
            await setup.Groups.Where(g => g.GroupId == group.GroupId)
                .ExecuteUpdateAsync(s => s.SetProperty(g => g.DeletedAt, DateTime.UtcNow));
        }

        // Step 6 - Act
        var trashedResults = await TryAllMoneyActions(owner);

        // Step 6 - Assert
        Assert.Multiple(() =>
        {
            Assert.That(trashedResults.Submit, Is.InstanceOf<NotFoundResult>(), "Step 6: group in Trash, AddContribution -> 404");
            Assert.That(trashedResults.Approve, Is.InstanceOf<NotFoundResult>(), "Step 6: group in Trash, ApproveContribution -> 404");
            Assert.That(trashedResults.Record, Is.InstanceOf<NotFoundResult>(), "Step 6: group in Trash, RecordPayment -> 404");
            Assert.That(trashedResults.Ledger, Is.InstanceOf<NotFoundResult>(), "Step 6: group in Trash, AddTransaction -> 404");
            Assert.That(trashedResults.Summary, Is.InstanceOf<NotFoundResult>(), "Step 6: group in Trash, SummaryData -> 404");
        });

        // ---------- Step 7: no refused request in steps 1-6 wrote anything ----------
        // Step 7 - Assert
        using var db = _db.CreateContext();
        Assert.Multiple(() =>
        {
            Assert.That(db.Contributions.Count(), Is.EqualTo(1), "Step 7: only the seeded payment");
            Assert.That(db.Contributions.Single().Status, Is.EqualTo("Waiting for Approval"), "Step 7: seeded payment not reviewed");
            Assert.That(db.FinancialTransactions.Count(), Is.Zero, "Step 7: no ledger entries");
            Assert.That(db.ActivityLogs.Count(), Is.Zero, "Step 7: no activity logs");
            Assert.That(db.Notifications.Count(), Is.Zero, "Step 7: no notifications");
        });
    }
}
