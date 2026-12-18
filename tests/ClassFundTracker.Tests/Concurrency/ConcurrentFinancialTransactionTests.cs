using System.Globalization;
using ClassFundTracker.Controllers;
using ClassFundTracker.Tests.Infrastructure;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Tests.Concurrency;

// TC19 Concurrent Financial Transactions (SQL Server LocalDB).
// Step 1: different money actions on the SAME member's balance at the same moment: two admins' Record Payment
// (DashboardController.RecordPayment), Mark Paid (MarkMemberPaid, a serializable transaction) and the member's own
// submission (AddContribution). All take the Subclass row lock first, so they run one after another and each one
// re-checks the balance. SQL Server decides the order; the amounts are chosen so that in EVERY order exactly one of
// them succeeds (500 is owed: 300 + 300 doesn't fit, Mark Paid refuses a changed balance or a waiting payment).
// Step 2: manual ledger entries (AddTransaction, no Subclass lock) and a Record Payment for another member, all
// started together: every committed entry and its log exist exactly once and the group balance adds up exactly.
[TestFixture]
public class ConcurrentFinancialTransactionTests
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(60);

    private SqlServerTestDatabase? _db;

    [SetUp]
    public void SetUp() => _db = SqlServerTestDatabase.Create();

    [TearDown]
    public void TearDown() => _db?.Dispose();

    // Reads one property of the anonymous object a JSON action returns.
    private static object? Prop(object? value, string name) => value?.GetType().GetProperty(name)?.GetValue(value);

    private static IEnumerable<string> ModelErrors(Controller controller) =>
        controller.ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage);

    [Test]
    public async Task TC19_ConcurrentFinancialTransactions()
    {
        // Arrange
        var db = _db!;
        var owner = db.AddUser("Olivia Owner");
        var adminUser = db.AddUser("Adam Admin");
        var payerUser = db.AddUser("Mark Member");
        var otherUser = db.AddUser("Nina Member");
        var group = db.AddGroup(owner);
        db.AddMember(group, adminUser, GroupRoles.Admin);
        var payer = db.AddMember(group, payerUser);
        var other = db.AddMember(group, otherUser);
        var fund = db.AddSubclass(group, amountPerMember: 500m);
        var date = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-2).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        // ---------- Step 1: Record Payment x2, Mark Paid and the member's submission race for one balance ----------
        // Step 1 - Arrange: every request is built from the page as it was: nothing paid, 500 left.
        var recordA = TestControllers.Dashboard(db.CreateContext, adminUser);
        var recordB = TestControllers.Dashboard(db.CreateContext, owner);
        var markPaid = TestControllers.Dashboard(db.CreateContext, owner);
        var submit = TestControllers.Dashboard(db.CreateContext, payerUser);
        RecordPaymentViewModel RecordForm() => new()
        {
            FundId = fund.FundId, GroupMemberId = payer.GroupMemberId, Amount = "300", PaymentDate = date
        };

        // Step 1 - Act
        IActionResult[] raced;
        await using (var holder = await FundLockHolder.AcquireAsync(db, fund.FundId))
        {
            var requests = new[]
            {
                Task.Run(() => recordA.RecordPayment(RecordForm())),
                Task.Run(() => recordB.RecordPayment(RecordForm())),
                Task.Run(() => markPaid.MarkMemberPaid(new MarkPaidViewModel
                {
                    FundId = fund.FundId, GroupMemberId = payer.GroupMemberId, AmountLeft = "500", PaymentDate = date
                })),
                Task.Run(() => submit.AddContribution(new AddContributionViewModel { FundId = fund.FundId, Amount = "300", PaymentDate = date }))
            };

            await holder.WaitUntilQueuedAsync(requests.Length, requests, Deadline);
            await holder.ReleaseAsync();
            raced = await Task.WhenAll(requests).WaitAsync(Deadline);
        }

        // Step 1 - Assert
        // Who won, as each action reports it: Record Payment and submission redirect on success and show the form
        // again when refused; Mark Paid always redirects and reports through TempData.
        var recordAWon = raced[0] is RedirectToActionResult;
        var recordBWon = raced[1] is RedirectToActionResult;
        var markPaidWon = markPaid.TempData["Success"] != null;
        var submitWon = raced[3] is RedirectToActionResult;
        var winners = new[] { recordAWon, recordBWon, markPaidWon, submitWon }.Count(w => w);
        var refusalTexts = new[] { recordA, recordB, submit }.SelectMany(ModelErrors)
            .Append(markPaid.TempData["Error"] as string ?? string.Empty).ToList();

        decimal step1Income;
        using (var read = db.CreateContext())
        {
            var obligations = await read.Obligations.AsNoTracking()
                .Where(o => o.FundId == fund.FundId && o.GroupMemberId == payer.GroupMemberId).ToListAsync();
            var contributions = await read.Contributions.AsNoTracking()
                .Where(c => c.Obligation.FundId == fund.FundId && c.Obligation.GroupMemberId == payer.GroupMemberId).ToListAsync();
            var saved = contributions.SingleOrDefault();
            var income = await read.FinancialTransactions.AsNoTracking().Where(t => t.GroupId == group.GroupId).ToListAsync();
            var logs = saved == null ? 0 : read.ActivityLogs.Count(l => l.EntityType == "Contribution" && l.EntityId == saved.ContributionId);
            step1Income = income.Where(t => t.Type == "Income").Sum(t => t.Amount);

            Assert.Multiple(() =>
            {
                Assert.That(winners, Is.EqualTo(1), "Step 1: exactly one of the four operations succeeds, whatever the order");
                Assert.That(raced[0] is RedirectToActionResult || raced[0] is ViewResult, Is.True, "Step 1: Record Payment A answered normally");
                Assert.That(raced[1] is RedirectToActionResult || raced[1] is ViewResult, Is.True, "Step 1: Record Payment B answered normally");
                Assert.That(raced[2], Is.InstanceOf<RedirectToActionResult>(), "Step 1: Mark Paid answered normally (it always redirects)");
                Assert.That(raced[3] is RedirectToActionResult || raced[3] is ViewResult, Is.True, "Step 1: submission answered normally");
                Assert.That(refusalTexts, Has.None.Contains("couldn't"), "Step 1: refusals are balance rules, never database failures");

                Assert.That(obligations, Has.Count.EqualTo(1), "Step 1: one obligation for the member");
                Assert.That(contributions, Has.Count.EqualTo(1), "Step 1: exactly one payment saved");
                Assert.That(contributions.Sum(c => c.Amount), Is.LessThanOrEqualTo(500m), "Step 1: approved + waiting never exceed the 500 owed");
                Assert.That(logs, Is.EqualTo(1), "Step 1: exactly one log for the saved payment");

                if (markPaidWon)
                {
                    Assert.That(saved?.Status, Is.EqualTo("Approved"), "Step 1 (Mark Paid won): payment Approved");
                    Assert.That(saved?.Amount, Is.EqualTo(500m), "Step 1 (Mark Paid won): the full 500 recorded");
                }
                else if (recordAWon || recordBWon)
                {
                    Assert.That(saved?.Status, Is.EqualTo("Approved"), "Step 1 (Record Payment won): payment Approved");
                    Assert.That(saved?.Amount, Is.EqualTo(300m), "Step 1 (Record Payment won): 300 recorded");
                }
                else if (submitWon)
                {
                    Assert.That(saved?.Status, Is.EqualTo("Waiting for Approval"), "Step 1 (submission won): payment waits for approval");
                    Assert.That(saved?.Amount, Is.EqualTo(300m), "Step 1 (submission won): 300 submitted");
                    Assert.That(saved?.SubmittedById, Is.EqualTo(payerUser.Id), "Step 1 (submission won): submitted by the member");
                }

                var expectedEntries = saved?.Status == "Approved" ? 1 : 0;
                Assert.That(income, Has.Count.EqualTo(expectedEntries), "Step 1: an Income entry exists only for an approved payment");
                Assert.That(income.Count(t => t.ContributionId == saved?.ContributionId && t.Amount == saved?.Amount), Is.EqualTo(expectedEntries),
                    "Step 1: that entry is linked to the payment and has its amount");
            });
        }

        // ---------- Step 2: manual ledger entries and another member's Record Payment at the same moment ----------
        // Step 2 - Arrange
        var entries = new[]
        {
            new AddTransactionViewModel { GroupId = group.GroupId, Type = "Income", Amount = "1000", Payer = "other",
                PaidByName = "Alumni Association", Description = "Alumni donation", Date = date },
            new AddTransactionViewModel { GroupId = group.GroupId, Type = "Income", Amount = "150.25",
                Payer = payer.GroupMemberId.ToString(CultureInfo.InvariantCulture), Description = "Sold old banners", Date = date },
            new AddTransactionViewModel { GroupId = group.GroupId, Type = "Expense", Amount = "350.75", Payer = "other",
                PaidByName = "Print shop", Description = "T-shirt printing deposit", Date = date,
                FundId = fund.FundId.ToString(CultureInfo.InvariantCulture) },
            new AddTransactionViewModel { GroupId = group.GroupId, Type = "Expense", Amount = "99.50",
                Payer = other.GroupMemberId.ToString(CultureInfo.InvariantCulture), Description = "Snacks for the meeting", Date = date }
        };
        var ledgerControllers = entries.Select((_, i) => TestControllers.Dashboard(db.CreateContext, i % 2 == 0 ? owner : adminUser)).ToList();
        var otherRecorder = TestControllers.Dashboard(db.CreateContext, adminUser);
        var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Step 2 - Act: every request waits at the same gate and starts at once (no Subclass lock is held here).
        var ledgerRequests = entries.Select((form, i) => Task.Run(async () =>
        {
            await startGate.Task;
            return await ledgerControllers[i].AddTransaction(form);
        })).ToArray();
        var otherRequest = Task.Run(async () =>
        {
            await startGate.Task;
            return await otherRecorder.RecordPayment(new RecordPaymentViewModel
            {
                FundId = fund.FundId, GroupMemberId = other.GroupMemberId, Amount = "250", PaymentDate = date
            });
        });
        startGate.SetResult();
        var ledgerResults = await Task.WhenAll(ledgerRequests).WaitAsync(Deadline);
        var otherResult = await otherRequest.WaitAsync(Deadline);

        // Step 2 - Assert
        using (var read = db.CreateContext())
        {
            var ledger = await read.FinancialTransactions.AsNoTracking().Where(t => t.GroupId == group.GroupId).ToListAsync();
            var transactionLogs = await read.ActivityLogs.AsNoTracking()
                .Where(l => l.GroupId == group.GroupId && l.Action == "Recorded" && l.EntityType == "Transaction")
                .Select(l => l.EntityId).ToListAsync();
            var otherPayments = await read.Contributions.AsNoTracking()
                .Where(c => c.Obligation.FundId == fund.FundId && c.Obligation.GroupMemberId == other.GroupMemberId).ToListAsync();
            var otherPayment = otherPayments.SingleOrDefault();
            var otherPaymentId = otherPayment?.ContributionId;
            var expectedBalance = step1Income + 1000m + 150.25m + 250m - 350.75m - 99.50m;

            Assert.Multiple(() =>
            {
                for (var i = 0; i < entries.Length; i++)
                {
                    Assert.That(Prop((ledgerResults[i] as JsonResult)?.Value, "success"), Is.EqualTo(true), $"Step 2: manual entry \"{entries[i].Description}\" saved");

                    var form = entries[i];
                    var rows = ledger.Where(t => t.Description == form.Description).ToList();
                    Assert.That(rows, Has.Count.EqualTo(1), $"Step 2: \"{form.Description}\" recorded exactly once");
                    Assert.That(rows.SingleOrDefault()?.Amount, Is.EqualTo(decimal.Parse(form.Amount!, CultureInfo.InvariantCulture)),
                        $"Step 2: \"{form.Description}\" amount");
                    Assert.That(rows.SingleOrDefault()?.Type, Is.EqualTo(form.Type), $"Step 2: \"{form.Description}\" type");
                    Assert.That(transactionLogs.Count(id => id == rows.SingleOrDefault()?.TransactionId), Is.EqualTo(1),
                        $"Step 2: \"{form.Description}\" has exactly one log");
                }
                Assert.That(transactionLogs, Has.Count.EqualTo(entries.Length), "Step 2: one Transaction log per manual entry, no more");

                Assert.That(otherResult, Is.InstanceOf<RedirectToActionResult>(), "Step 2: the other member's payment recorded");
                Assert.That(otherPayments, Has.Count.EqualTo(1), "Step 2: the other member's payment saved once");
                Assert.That(otherPayment?.Status, Is.EqualTo("Approved"), "Step 2: recorded payments are Approved");
                Assert.That(ledger.Count(t => t.ContributionId == otherPayment?.ContributionId), Is.EqualTo(1), "Step 2: its Income entry exists exactly once");
                Assert.That(read.ActivityLogs.Count(l => l.EntityType == "Contribution" && l.Action == "Recorded" && l.EntityId == otherPaymentId),
                    Is.EqualTo(1), "Step 2: its log exists exactly once");

                Assert.That(ledger, Has.Count.EqualTo((step1Income > 0m ? 1 : 0) + entries.Length + 1), "Step 2: no missing or duplicate ledger entries");
                Assert.That(ledger.Sum(t => t.Type == "Income" ? t.Amount : -t.Amount), Is.EqualTo(expectedBalance),
                    "Step 2: group balance = every committed income minus every expense");
            });
        }
    }
}
