using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace ClassFundTracker.Services;

// Sends real email through an SMTP server (Gmail: smtp.gmail.com:587, STARTTLS, App Password).
//
// Logging rule: only the subject, a masked recipient and the error TYPE are logged. Never the body
// (it contains password-reset links/tokens), the full address, the username or the password.
// Any failure is reported to the caller as EmailDeliveryException, which carries no details.
public sealed class SmtpEmailService : IEmailService
{
    private const int TimeoutMilliseconds = 20_000;

    private readonly SmtpOptions _options;
    private readonly ILogger<SmtpEmailService> _log;

    public SmtpEmailService(IOptions<SmtpOptions> options, ILogger<SmtpEmailService> log)
    {
        _options = options.Value;
        _log = log;
    }

    public async Task SendAsync(string to, string subject, string htmlBody)
    {
        var recipient = EmailLogging.MaskAddress(to);

        using var client = new SmtpClient { Timeout = TimeoutMilliseconds };
        try
        {
            var message = new MimeMessage();
            // Startup validation (SmtpOptions.IsComplete) guarantees these values are present.
            message.From.Add(new MailboxAddress(_options.SenderName, _options.SenderEmail!));
            message.To.Add(MailboxAddress.Parse(to));
            message.Subject = subject;
            message.Body = new BodyBuilder { HtmlBody = htmlBody }.ToMessageBody();

            // StartTls (not StartTlsWhenAvailable): the connection fails rather than sending in plain text.
            await client.ConnectAsync(_options.Host, _options.Port, SecureSocketOptions.StartTls);
            await client.AuthenticateAsync(_options.Username!, _options.Password!);
            await client.SendAsync(new SendRequest(message));

            _log.LogInformation("Email \"{Subject}\" sent to {Recipient}.", subject, recipient);
        }
        catch (Exception ex)
        {
            // The status code (when the server gave one) helps diagnose, e.g. 535 = App Password rejected.
            var status = ex is SmtpCommandException command ? ((int)command.StatusCode).ToString() : "n/a";
            _log.LogError("Email \"{Subject}\" to {Recipient} could not be sent ({ErrorType}, SMTP status {Status}).",
                subject, recipient, ex.GetType().Name, status);

            throw new EmailDeliveryException();
        }
        finally
        {
            if (client.IsConnected)
            {
                try { await client.DisconnectAsync(quit: true); }
                catch (Exception) { /* the message was already handled; closing is best effort */ }
            }
        }
    }
}
