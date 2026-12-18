using System.Globalization;
using ClassFundTracker.Models;
using ClassFundTracker.Tests.Infrastructure;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Tests.Data;

// TC10 Ledger and Financial Summary.
// The group's money: manual ledger entries (AddTransaction) and the balance and totals the Summary shows
// (SummaryData). Group balance = income - expenses, and only APPROVED contributions are income.
// (Members being refused ledger entries is part of TC11.)
[TestFixture]
public class LedgerAndBalanceTests
{
    private TestDatabase _db = null!;

    [SetUp]
    public void SetUp() => _db = new TestDatabase();

    [TearDown]
    public void TearDown() => _db.Dispose();

    private static string UtcDate(int addDays) =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(addDays).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // The JSON endpoints return anonymous objects; read one property by name.
    private static object? Prop(object? value, string name) => value?.GetType().GetProperty(name)?.GetValue(value);

    [Test]
    public async Task TC10_LedgerAndFinancialSummary()
    {
        // Arrange (Owner + two members, a 500-per-member Subclass with no selection: all three are involved,
        // 1,500 expected)
        var owner = _db.AddUser("Olivia Owner");
        var memberUser = _db.AddUser("Mark Member");
        var secondUser = _db.AddUser("Nina Member");
        var group = _db.AddGroup(owner);
        var member = _db.AddMember(group, memberUser);
        _db.AddMember(group, secondUser);
        var fund = _db.AddSubclass(group, amountPerMember: 500m);

        Task<IActionResult> AddEntry(string type, string amount, string payer, string? fundId = null) =>
            TestControllers.Dashboard(_db, owner).AddTransaction(new AddTransactionViewModel
            {
                GroupId = group.GroupId,
                Type = type,
                Amount = amount,
                Payer = payer,
                PaidByName = payer == "other" ? "Barangay donation" : null,
                Description = type == "Income" ? "Donation" : "Printing of tarpaulin",
                Date = UtcDate(-1),
                FundId = fundId
            });

        Task<IActionResult> Submit(ApplicationUser user, string amount) =>
            TestControllers.Dashboard(_db, user).AddContribution(new AddContributionViewModel
            {
                FundId = fund.FundId,
                Amount = amount,
                PaymentDate = UtcDate(-1)
            });

        int ContributionOf(ApplicationUser user)
        {
            using var db = _db.CreateContext();
            return db.Contributions.Single(c => c.SubmittedById == user.Id).ContributionId;
        }

        // ---------- Step 1: member payments, 500 approved and 300 rejected (rejected money must never count) ----------
        // Step 1 - Act
        var firstSubmit = await Submit(memberUser, "500");
        var secondSubmit = await Submit(secondUser, "300");

        // Step 1 - Assert (precondition: both submissions must exist before they can be reviewed)
        Assert.Multiple(() =>
        {
            Assert.That(firstSubmit, Is.InstanceOf<RedirectToActionResult>(), "Step 1 (precondition): submitting 500 succeeds");
            Assert.That(secondSubmit, Is.InstanceOf<RedirectToActionResult>(), "Step 1 (precondition): submitting 300 succeeds");
        });

        // Step 1 - Act (review)
        await TestControllers.Dashboard(_db, owner).ApproveContribution(ContributionOf(memberUser));
        await TestControllers.Dashboard(_db, owner).RejectContribution(ContributionOf(secondUser));

        // ---------- Step 2: manual entries (outside donation, expense paid by a member, expense for the Subclass) ----------
        // Step 2 - Act
        var income = await AddEntry("Income", "1,000", "other");
        await AddEntry("Expense", "250.75", member.GroupMemberId.ToString(CultureInfo.InvariantCulture));
        var lastExpense = await AddEntry("Expense", "100", "other", fund.FundId.ToString(CultureInfo.InvariantCulture));

        // Step 2 - Assert
        using (var db = _db.CreateContext())
        {
            var manual = await db.FinancialTransactions.Where(t => t.ContributionId == null)
                .OrderBy(t => t.TransactionId).ToListAsync();
            Assert.Multiple(() =>
            {
                Assert.That(Prop((income as JsonResult)?.Value, "success"), Is.EqualTo(true), "Step 2: income saved");
                // 500 approved + 1,000 income - 250.75 - 100 expenses.
                Assert.That(Prop((lastExpense as JsonResult)?.Value, "balance"), Is.EqualTo(1149.25m), "Step 2: group balance");
                Assert.That(manual.Select(t => t.Type), Is.EqualTo(new[] { "Income", "Expense", "Expense" }), "Step 2: entry types");
                Assert.That(manual.ElementAtOrDefault(0)?.PaidByName, Is.EqualTo("Barangay donation"), "Step 2: outside payer name");
                Assert.That(manual.ElementAtOrDefault(1)?.PaidById, Is.EqualTo(memberUser.Id), "Step 2: member payer");
                Assert.That(manual.ElementAtOrDefault(2)?.FundId, Is.EqualTo(fund.FundId), "Step 2: expense linked to the Subclass");
                Assert.That(manual.All(t => t.RecordedById == owner.Id), Is.True, "Step 2: recorded by the admin");
                Assert.That(db.ActivityLogs.Count(l => l.EntityType == "Transaction"), Is.EqualTo(3), "Step 2: activity logs");
            });
        }

        // ---------- Step 3: a payer and a Subclass from another group are refused (form IDs are only hints) ----------
        // Step 3 - Arrange
        var otherGroup = _db.AddGroup(_db.AddUser("Oscar Other"), "BSCS 1-B");
        var outsider = _db.AddMember(otherGroup, _db.AddUser("Paula Outsider"));
        var otherFund = _db.AddSubclass(otherGroup);

        // Step 3 - Act
        var tampered = await AddEntry("Expense", "100",
            outsider.GroupMemberId.ToString(CultureInfo.InvariantCulture),
            otherFund.FundId.ToString(CultureInfo.InvariantCulture));

        // Step 3 - Assert
        var errors = Prop((tampered as BadRequestObjectResult)?.Value, "errors") as IDictionary<string, string>;
        using (var db = _db.CreateContext())
        {
            Assert.Multiple(() =>
            {
                Assert.That(tampered, Is.InstanceOf<BadRequestObjectResult>(), "Step 3: refused");
                Assert.That(errors?.Keys, Is.EquivalentTo(new[] { "Payer", "FundId" }), "Step 3: field errors");
                Assert.That(db.FinancialTransactions.Count(), Is.EqualTo(4), "Step 3: nothing saved");
            });
        }

        // ---------- Step 4: any active member reads the Summary; it counts only approved money minus expenses ----------
        // Step 4 - Act (the range covers every date used above in any time zone)
        var result = await TestControllers.Dashboard(_db, secondUser)
            .SummaryData(group.GroupId, "custom", UtcDate(-30), UtcDate(1));

        // Step 4 - Assert
        Assert.That(result, Is.InstanceOf<JsonResult>(), "Step 4 (precondition): the Summary returns JSON data");
        var summary = (SummaryResultViewModel)((JsonResult)result).Value!;
        var row = summary.Funds.Single();
        Assert.Multiple(() =>
        {
            Assert.That(summary.CurrentBalance, Is.EqualTo(1149.25m), "Step 4: balance, rejected 300 not counted");
            Assert.That(summary.TotalContribution, Is.EqualTo(1500m), "Step 4: income, 500 approved + 1,000 donation");
            Assert.That(summary.TotalExpense, Is.EqualTo(350.75m), "Step 4: expenses, 250.75 + 100");
            Assert.That(summary.LeftToCollect, Is.EqualTo(1000m), "Step 4: left to collect, 1,500 expected - 500 approved");

            Assert.That(row.TotalExpected, Is.EqualTo(1500m), "Step 4: Subclass expected (3 members x 500)");
            Assert.That(row.Collected, Is.EqualTo(500m), "Step 4: Subclass collected, approved only");
            Assert.That(row.LeftToCollect, Is.EqualTo(1000m), "Step 4: Subclass left to collect");
            Assert.That(row.TotalExpense, Is.EqualTo(100m), "Step 4: Subclass expenses, only the linked one");
            Assert.That(row.MembersFullyPaid, Is.EqualTo(1), "Step 4: members fully paid");
            Assert.That(row.MemberCount, Is.EqualTo(3), "Step 4: members involved");
        });
    }
}
