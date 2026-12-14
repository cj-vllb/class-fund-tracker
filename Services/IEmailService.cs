namespace ClassFundTracker.Services;

public interface IEmailService
{
    // Throws EmailDeliveryException when the message could not be delivered.
    Task SendAsync(string to, string subject, string htmlBody);
}

// DEVELOPMENT FALLBACK ONLY: used when the Smtp settings are not configured (see EmailServiceSetup).
// It does NOT send anything and never logs the body, which can contain a password-reset link.
// Production never uses this class: it requires a complete Smtp configuration at startup.
public class ConsoleEmailService : IEmailService
{
    private readonly ILogger<ConsoleEmailService> _log;
    public ConsoleEmailService(ILogger<ConsoleEmailService> log) => _log = log;

    public Task SendAsync(string to, string subject, string htmlBody)
    {
        _log.LogWarning(
            "SMTP is not configured, so the email \"{Subject}\" to {Recipient} was NOT sent. " +
            "Set the Smtp settings with dotnet user-secrets to send real email.",
            subject, EmailLogging.MaskAddress(to));
        return Task.CompletedTask;
    }
}
