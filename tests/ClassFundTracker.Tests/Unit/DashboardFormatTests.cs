using ClassFundTracker.ViewModels;

namespace ClassFundTracker.Tests.Unit;

// TC01 Dashboard Currency Formatting.
// DashboardFormat.Money is how every peso amount is shown in the app: the peso sign (U+20B1) directly followed
// by the amount with thousands separators and two decimals, always in the invariant culture. MoneyOrDash shows
// a dash when no amount is known.
[TestFixture]
public class DashboardFormatTests
{
    [Test]
    [SetCulture("de-DE")]   // a German server would normally write 1200.5 as "1.200,50"; every check below must not
    public void TC01_DashboardCurrencyFormatting()
    {
        // Arrange
        var moneyCases = new (decimal Amount, string Expected, string Case)[]
        {
            (1200m, "₱1,200.00", "positive amount"),
            (0m, "₱0.00", "zero"),
            (-500m, "₱-500.00", "negative amount: the sign comes after the peso sign"),
            (1234567.5m, "₱1,234,567.50", "thousands separators"),
            (10.125m, "₱10.13", "rounds to two decimals (up)"),
            (10.124m, "₱10.12", "rounds to two decimals (down)"),
            (1200.5m, "₱1,200.50", "invariant format under a comma-decimal culture"),
        };

        // Act
        var moneyResults = moneyCases.Select(c => DashboardFormat.Money(c.Amount)).ToList();
        string dashForNull = DashboardFormat.MoneyOrDash(null);
        string dashForAmount = DashboardFormat.MoneyOrDash(1200m);

        // Assert
        Assert.Multiple(() =>
        {
            for (var i = 0; i < moneyCases.Length; i++)
            {
                Assert.That(moneyResults[i], Is.EqualTo(moneyCases[i].Expected), $"Step 1 Money: {moneyCases[i].Case}");
            }

            Assert.That(dashForNull, Is.EqualTo("—"), "Step 2 MoneyOrDash: no amount shows a dash");
            Assert.That(dashForAmount, Is.EqualTo("₱1,200.00"), "Step 2 MoneyOrDash: an amount is formatted");
        });
    }
}
