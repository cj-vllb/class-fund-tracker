using ClassFundTracker.Services;

namespace ClassFundTracker.Tests.Unit;

// TC02 Money Input Validation.
// MoneyInput.TryParse decides which typed peso amounts are understood at all. A comma is only ever a thousands
// separator, never a decimal point. Range rules (> 0, two decimals, maximum) belong to the controllers'
// TryParseMoney; MoneyInput only checks the format.
[TestFixture]
public class MoneyInputTests
{
    [Test]
    [SetCulture("de-DE")]   // in German "1,000" would mean one; Fund-o must still read it as one thousand
    public void TC02_MoneyInputValidation()
    {
        // Arrange
        var accepted = new (string Text, decimal Value)[]
        {
            ("1000", 1000m),
            ("10500.50", 10500.50m),
            ("1,000", 1000m),
            ("10,500.50", 10500.50m),
            ("1,000,000", 1000000m),
            ("1,000.50", 1000.50m),
            ("0.5", 0.5m),
            (".5", 0.5m),
            ("  250  ", 250m),
            // Well-formed numbers whose range the caller rejects (> 0, at most two decimals).
            ("0", 0m),
            ("1.234", 1.234m),
        };

        var rejected = new (string? Text, string Reason)[]
        {
            ("1,5", "comma used as a decimal point"),
            ("1,00", "group of two digits"),
            ("10,0000", "group of four digits"),
            (",100", "starts with a separator"),
            ("1,,000", "double separator"),
            ("0,100", "leading zero group"),
            ("1 000", "space as separator"),
            ("1.000,50", "European format"),
            (null, "missing"),
            ("", "empty"),
            (".", "decimal point only"),
            ("100.", "trailing decimal point"),
            ("1.2.3", "two decimal points"),
            ("-5", "negative sign"),
            ("+5", "plus sign"),
            ("1e3", "exponent"),
            ("abc", "letters"),
            ("₱100", "currency sign"),
            ("100 pesos", "trailing text"),
            ("١٢٣", "non-ASCII (Arabic-Indic) digits"),
            (new string('1', 33), "longer than 32 characters"),
        };

        // Act
        var acceptedResults = accepted
            .Select(c => (Ok: MoneyInput.TryParse(c.Text, out decimal value), Value: value))
            .ToList();
        var rejectedResults = rejected
            .Select(c => (Ok: MoneyInput.TryParse(c.Text, out decimal value), Value: value))
            .ToList();

        // Assert
        Assert.Multiple(() =>
        {
            for (var i = 0; i < accepted.Length; i++)
            {
                Assert.That(acceptedResults[i].Ok, Is.True, $"Step 1 accepted: \"{accepted[i].Text}\" should be accepted");
                Assert.That(acceptedResults[i].Value, Is.EqualTo(accepted[i].Value), $"Step 1 accepted: \"{accepted[i].Text}\" value");
            }

            for (var i = 0; i < rejected.Length; i++)
            {
                Assert.That(rejectedResults[i].Ok, Is.False, $"Step 2 rejected: \"{rejected[i].Text}\" should be rejected: {rejected[i].Reason}");
                Assert.That(rejectedResults[i].Value, Is.EqualTo(0m), $"Step 2 rejected: \"{rejected[i].Text}\" leaves the value at zero");
            }
        });
    }
}
