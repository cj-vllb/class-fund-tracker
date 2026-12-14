namespace ClassFundTracker.Services;

// Settings for outgoing email (configuration section "Smtp").
// Only the non-secret defaults live here. The sender address, username and App Password come from
// .NET User Secrets (local development) or Azure App Service application settings (production):
// never from appsettings*.json, source code or Git.
public sealed class SmtpOptions
{
    public const string SectionName = "Smtp";

    public string Host { get; set; } = "smtp.gmail.com";
    public int Port { get; set; } = 587;            // STARTTLS
    public string? SenderEmail { get; set; }
    public string SenderName { get; set; } = "Fund-o";
    public string? Username { get; set; }
    public string? Password { get; set; }           // Gmail App Password. Never log it.

    // True when every value needed to actually send mail is present.
    public bool IsComplete =>
        !string.IsNullOrWhiteSpace(Host) && Port > 0 &&
        !string.IsNullOrWhiteSpace(SenderEmail) &&
        !string.IsNullOrWhiteSpace(Username) &&
        !string.IsNullOrWhiteSpace(Password);
}

// The trusted public address of the site (configuration section "App"), e.g. "https://fund-o.example.com".
// Links in emails are built from this value, never from the request's Host header.
public sealed class PublicUrlOptions
{
    public const string SectionName = "App";

    public string? PublicBaseUrl { get; set; }

    // Scheme + host (+ port) only: no path, query or fragment. Http is accepted only when allowHttp is true.
    public static bool IsValidBaseUrl(string? value, bool allowHttp) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || (allowHttp && uri.Scheme == Uri.UriSchemeHttp))
        && uri.AbsolutePath == "/"
        && string.IsNullOrEmpty(uri.Query)
        && string.IsNullOrEmpty(uri.Fragment)
        && string.IsNullOrEmpty(uri.UserInfo);
}

// Thrown by an IEmailService when a message could not be delivered. The message is deliberately
// generic: no server responses, addresses or credentials.
public sealed class EmailDeliveryException : Exception
{
    public EmailDeliveryException() : base("The email could not be sent.") { }
}

internal static class EmailLogging
{
    // "jane.doe@gmail.com" -> "j***@gmail.com". Enough to tell messages apart in logs without storing the address.
    public static string MaskAddress(string address)
    {
        var at = address.IndexOf('@');
        if (at <= 0) return "***";
        return address[0] + "***" + address[at..];
    }
}
