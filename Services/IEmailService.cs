namespace ClassFundTracker.Services;

public interface IEmailService
{
    Task SendAsync(string to, string subject, string htmlBody);
}

// DEV ONLY: writes the email (including the reset link) to the console instead of sending it.
// Replace with an SMTP / SendGrid / MailKit implementation before going live.
public class ConsoleEmailService : IEmailService
{
    private readonly ILogger<ConsoleEmailService> _log;
    public ConsoleEmailService(ILogger<ConsoleEmailService> log) => _log = log;

    public Task SendAsync(string to, string subject, string htmlBody)
    {
        _log.LogWarning("EMAIL to {To} | {Subject}\n{Body}", to, subject, htmlBody);
        return Task.CompletedTask;
    }
}
