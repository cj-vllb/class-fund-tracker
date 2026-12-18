using ClassFundTracker.ViewModels;

namespace ClassFundTracker.Tests.Unit;

// TC04 Subclass Frequency Validation.
// A Subclass's frequency is only a label (no recurring charges are generated). Normalize validates the submitted
// value (exact option values only), FromFund reads a stored value safely, and Label shows it.
[TestFixture]
public class SubclassFrequencyTests
{
    [Test]
    public void TC04_SubclassFrequencyValidation()
    {
        // Arrange
        // Normalize: what a submitted form may contain (null = rejected).
        var normalizeCases = new (string? Input, string? Expected, string Case)[]
        {
            ("Weekly", "Weekly", "valid value"),
            ("Monthly", "Monthly", "valid value"),
            ("Quarterly", "Quarterly", "valid value"),
            ("Yearly", "Yearly", "valid value"),
            ("OneTime", "OneTime", "valid value"),
            (null, "OneTime", "missing defaults to OneTime"),
            ("", "OneTime", "empty defaults to OneTime"),
            ("  Monthly ", "Monthly", "surrounding spaces are trimmed"),
            ("Daily", null, "unknown value is rejected"),
            ("weekly", null, "wrong case is rejected"),
            ("One-time", null, "label text is rejected"),
        };

        // FromFund: a stored value is shown as itself, or as OneTime when it is not a known option.
        var fromFundCases = new (string Stored, string Expected)[]
        {
            ("Quarterly", "Quarterly"),
            ("Daily", "OneTime"),
        };

        // Label: the text shown in the UI.
        var labelCases = new (string? Value, string Expected)[]
        {
            ("OneTime", "One-time"),
            ("Weekly", "Weekly"),
            ("Monthly", "Monthly"),
            ("Quarterly", "Quarterly"),
            ("Yearly", "Yearly"),
            (null, "One-time"),
            ("Daily", "One-time"),
        };

        // Act
        var normalizeResults = normalizeCases.Select(c => SubclassFrequency.Normalize(c.Input)).ToList();
        var fromFundResults = fromFundCases.Select(c => SubclassFrequency.FromFund(c.Stored)).ToList();
        var labelResults = labelCases.Select(c => SubclassFrequency.Label(c.Value)).ToList();

        // Assert
        Assert.Multiple(() =>
        {
            for (var i = 0; i < normalizeCases.Length; i++)
            {
                Assert.That(normalizeResults[i], Is.EqualTo(normalizeCases[i].Expected),
                    $"Step 1 Normalize(\"{normalizeCases[i].Input}\"): {normalizeCases[i].Case}");
            }

            for (var i = 0; i < fromFundCases.Length; i++)
            {
                Assert.That(fromFundResults[i], Is.EqualTo(fromFundCases[i].Expected), $"Step 2 FromFund(\"{fromFundCases[i].Stored}\")");
            }

            for (var i = 0; i < labelCases.Length; i++)
            {
                Assert.That(labelResults[i], Is.EqualTo(labelCases[i].Expected), $"Step 3 Label(\"{labelCases[i].Value}\")");
            }
        });
    }
}
