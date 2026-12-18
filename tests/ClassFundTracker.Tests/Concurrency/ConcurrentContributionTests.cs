using System.Globalization;
using ClassFundTracker.Controllers;
using ClassFundTracker.Services;
using ClassFundTracker.Tests.Infrastructure;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Tests.Concurrency;

// TC17 Concurrent Contribution Submissions (SQL Server LocalDB).
// A member submits several payments at the same moment (several tabs, repeated clicks). Each request passes the
// early check in DashboardController.AddContribution on the same old data (500 still owed, no obligation yet).
// The protection under test: AddContribution takes the Subclass row lock (LockFundAsync) first inside its
// transaction and checks the balance again on the latest committed data, reusing an obligation another request
// has just created. So approved + waiting payments never exceed what is owed and only one obligation exists.
[TestFixture]
public class ConcurrentContributionTests
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(60);

    private SqlServerTestDatabase? _db;

    [SetUp]
    public void SetUp() => _db = SqlServerTestDatabase.Create();

    [TearDown]
    public void TearDown() => _db?.Dispose();

    [Test]
    public async Task TC17_ConcurrentContributionSubmissions()
    {
        // Arrange
        var db = _db!;
        var owner = db.AddUser("Olivia Owner");
        var adminUser = db.AddUser("Adam Admin");
        var memberUser = db.AddUser("Mark Member");
        var group = db.AddGroup(owner);
        db.AddMember(group, adminUser, GroupRoles.Admin);
        var member = db.AddMember(group, memberUser);
        var fund = db.AddSubclass(group, amountPerMember: 500m);
        var yesterday = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        // Five separate requests from the same member, each with its own controller, context and connection.
        var controllers = Enumerable.Range(0, 5).Select(_ => TestControllers.Dashboard(db.CreateContext, memberUser)).ToList();
        var refusedMessage = $"You can pay at most {DashboardFormat.Money(100m)} more.";

        // Act: all five pass their early checks and queue behind the held Subclass lock, then run one by one.
        IActionResult[] results;
        await using (var holder = await FundLockHolder.AcquireAsync(db, fund.FundId))
        {
            var requests = controllers
                .Select(c => Task.Run(() => c.AddContribution(new AddContributionViewModel
                {
                    FundId = fund.FundId, Amount = "200", PaymentDate = yesterday
                })))
                .ToArray();

            await holder.WaitUntilQueuedAsync(requests.Length, requests, Deadline);
            await holder.ReleaseAsync();
            results = await Task.WhenAll(requests).WaitAsync(Deadline);
        }

        // Assert
        var accepted = results.Count(r => r is RedirectToActionResult);
        var refused = controllers.Where((c, i) => results[i] is ViewResult).ToList();

        using var read = db.CreateContext();
        var obligations = await read.Obligations.AsNoTracking()
            .Where(o => o.FundId == fund.FundId && o.GroupMemberId == member.GroupMemberId).ToListAsync();
        var contributions = await read.Contributions.AsNoTracking()
            .Where(c => c.Obligation.FundId == fund.FundId).ToListAsync();
        var contributionIds = contributions.Select(c => c.ContributionId).ToList();
        var submittedLogIds = await read.ActivityLogs.AsNoTracking()
            .Where(l => l.GroupId == group.GroupId && l.Action == "Submitted" && l.EntityType == "Contribution")
            .Select(l => l.EntityId).ToListAsync();
        var managerNotifications = await read.Notifications.AsNoTracking()
            .Where(n => n.GroupId == group.GroupId && n.Type == NotificationTypes.ContributionSubmitted)
            .Select(n => n.UserId).ToListAsync();

        Assert.Multiple(() =>
        {
            Assert.That(accepted, Is.EqualTo(2), "Responses: exactly two submissions of 200 fit into 500 and are accepted");
            Assert.That(refused, Has.Count.EqualTo(3), "Responses: the other three are refused");
            foreach (var controller in refused)
            {
                var errors = controller.ModelState.TryGetValue(nameof(AddContributionViewModel.Amount), out var entry)
                    ? entry.Errors.Select(e => e.ErrorMessage).ToList()
                    : new List<string>();
                Assert.That(errors, Is.EqualTo(new[] { refusedMessage }),
                    "Responses: a refused submission is told the real remaining balance (not a database error)");
            }

            Assert.That(obligations, Has.Count.EqualTo(1), "Final state: concurrent first payments share ONE obligation");
            Assert.That(obligations.SingleOrDefault()?.ExpectedAmount, Is.EqualTo(500m), "Final state: obligation expects 500");
            Assert.That(contributions, Has.Count.EqualTo(2), "Final state: exactly two contributions saved");
            Assert.That(contributions.Select(c => c.Status), Is.All.EqualTo("Waiting for Approval"), "Final state: both wait for approval");
            Assert.That(contributions.Select(c => c.Amount), Is.All.EqualTo(200m), "Final state: each is 200");
            Assert.That(contributions.Sum(c => c.Amount), Is.LessThanOrEqualTo(500m), "Final state: waiting total never exceeds what is owed");
            Assert.That(contributions.Select(c => c.SubmittedById), Is.All.EqualTo(memberUser.Id), "Final state: submitted by the member");
            Assert.That(read.FinancialTransactions.Count(t => t.GroupId == group.GroupId), Is.Zero,
                "Final state: no ledger entry, because waiting payments are not money yet");

            Assert.That(submittedLogIds, Is.EquivalentTo(contributionIds.Cast<int?>()),
                "Audit trail: exactly one Submitted log per saved contribution, none for refused ones");
            Assert.That(managerNotifications.Count(id => id == owner.Id), Is.EqualTo(2), "Audit trail: the Owner is notified once per saved contribution");
            Assert.That(managerNotifications.Count(id => id == adminUser.Id), Is.EqualTo(2), "Audit trail: the Admin is notified once per saved contribution");
            Assert.That(managerNotifications, Has.Count.EqualTo(4), "Audit trail: nobody else is notified (not the submitting member)");
        });
    }
}
