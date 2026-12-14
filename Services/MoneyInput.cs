using System.Globalization;
using System.Text.RegularExpressions;

namespace ClassFundTracker.Services;

// Parses a peso amount typed by a user. Accepts plain numbers ("1000", "10500.50") and numbers with
// correctly placed thousands separators ("1,000", "10,500.50", "1,000,000").
//
// A comma is ONLY ever a thousands separator, never a decimal point: "1,5" and "10,50" are rejected,
// and so is badly grouped input ("1,00", "10,0000", ",100", "1,,000", "0,100"). After the format check the
// commas are removed and the rest is parsed with the invariant culture, so the result never depends on
// the server's regional settings. Range and decimal-place rules stay with each caller.
// wwwroot/js/group.js (window.FundoMoney) applies the same pattern in the browser.
public static class MoneyInput
{
    private static readonly Regex Pattern = new Regex(
        @"^(?:[1-9][0-9]{0,2}(?:,[0-9]{3})+|[0-9]+)?(?:\.[0-9]+)?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool TryParse(string? text, out decimal value)
    {
        value = 0m;
        var trimmed = (text ?? string.Empty).Trim();

        // At least one digit, and only the shapes the pattern allows.
        if (trimmed.Length == 0 || trimmed.Length > 32 || !trimmed.Any(char.IsAsciiDigit) || !Pattern.IsMatch(trimmed))
        {
            return false;
        }

        return decimal.TryParse(trimmed.Replace(",", string.Empty), NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out value);
    }
}
