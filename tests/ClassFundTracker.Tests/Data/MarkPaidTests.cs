using System.Globalization;
using ClassFundTracker.Tests.Infrastructure;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Tests.Data;

// TC09 Mark Paid and Balance Calculation.
// The "Mark Paid" checkbox (MarkMemberPaid) records exactly the member's remaining balance (expected - approved)
// as one Approved payment with its Income entry. It records nothing when the balance the admin saw is out of
// date or when the member has already paid in full.
[TestFixture]
public class MarkPaidTests
{
    private TestDatabase _db = null!;

    [SetUp]
    public void SetUp() => _db = new TestDatabase();

    [TearDown]
    public void TearDown() => _db.Dispose();

    [Test]
    public async Task TC09_MarkPaidAndBalanceCalculation()
    {
        // Arrange (500 owed, 200 already approved: 300 left)
        var owner = _db.AddUser("Olivia Owner");
        var group = _db.AddGroup(owner);
        var member = _db.AddMember(group, _db.AddUser("Mark Member"));
        var fund = _db.AddSubclass(group, amountPerMember: 500m);
        _db.AddContribution(fund, member, 200m, "Approved");

        async Task<(IActionResult Result, string? Error)> MarkPaid(string amountLeftShown)
        {
            var controller = TestControllers.Dashboard(_db, owner);
            var result = await controller.MarkMemberPaid(new MarkPaidViewModel
            {
                FundId = fund.FundId,
                GroupMemberId = member.GroupMemberId,
                AmountLeft = amountLeftShown,
                PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            });
            return (result, controller.TempData["Error"] as string);
        }

        // ---------- Step 1: an outdated balance (the page still showed 500 left) records nothing ----------
        // Step 1 - Act
        var (_, staleError) = await MarkPaid("500");

        // Step 1 - Assert
        using (var db = _db.CreateContext())
        {
            Assert.Multiple(() =>
            {
                Assert.That(staleError, Does.Contain("balance changed"), "Step 1: message");
                Assert.That(db.Contributions.Count(), Is.EqualTo(1), "Step 1: no contribution added");
                Assert.That(db.FinancialTransactions.Count(), Is.EqualTo(1), "Step 1: no ledger entry added");
            });
        }

        // ---------- Step 2: the correct balance records exactly the remaining 300; the member is paid in full ----------
        // Step 2 - Act
        var (paid, paidError) = await MarkPaid("300");

        // Step 2 - Assert
        using (var db = _db.CreateContext())
        {
            var approved = await db.Contributions.Where(c => c.Status == "Approved").Select(c => c.Amount).ToListAsync();
            var income = await db.FinancialTransactions.Select(t => t.Amount).ToListAsync();
            Assert.Multiple(() =>
            {
                Assert.That(paid, Is.InstanceOf<RedirectToActionResult>(), "Step 2: redirect");
                Assert.That(paidError, Is.Null, "Step 2: no error");
                Assert.That(approved, Is.EquivalentTo(new[] { 200m, 300m }), "Step 2: remaining balance recorded");
                Assert.That(income.Sum(), Is.EqualTo(500m), "Step 2: ledger totals the amount owed, not more");
                Assert.That(db.Obligations.Count(), Is.EqualTo(1), "Step 2: same obligation");
            });
        }

        // ---------- Step 3: already paid in full, nothing more is recorded ----------
        // Step 3 - Act
        var (_, fullError) = await MarkPaid("0");

        // Step 3 - Assert
        using (var db = _db.CreateContext())
        {
            Assert.Multiple(() =>
            {
                Assert.That(fullError, Does.Contain("already paid in full"), "Step 3: message");
                Assert.That(db.Contributions.Count(), Is.EqualTo(2), "Step 3: no contribution added");
                Assert.That(db.FinancialTransactions.Count(), Is.EqualTo(2), "Step 3: no ledger entry added");
            });
        }
    }
}
