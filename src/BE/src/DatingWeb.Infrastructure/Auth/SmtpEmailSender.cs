using System.Net;
using System.Net.Mail;
using DatingWeb.Application.Auth;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DatingWeb.Infrastructure.Auth;

public sealed class SmtpEmailSender : IEmailSender
{
    private readonly EmailVerificationOptions _options;
    private readonly ILogger<SmtpEmailSender> _logger;

    public SmtpEmailSender(
        IOptions<EmailVerificationOptions> options,
        ILogger<SmtpEmailSender> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public async Task SendEmailVerificationCodeAsync(
        string recipientEmail,
        string displayName,
        string code,
        DateTime expiresAt,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.SmtpHost)
            || string.IsNullOrWhiteSpace(_options.SmtpUserName)
            || string.IsNullOrWhiteSpace(_options.SmtpPassword)
            || string.IsNullOrWhiteSpace(_options.SenderEmail))
        {
            throw new InvalidOperationException("EmailVerification SMTP settings are incomplete.");
        }

        using var message = new MailMessage(
            new MailAddress(_options.SenderEmail, _options.SenderName),
            new MailAddress(recipientEmail))
        {
            Subject = "Ma xac nhan tai khoan Aura of Intimacy",
            Body = $"Chao {displayName},\n\nMa xac nhan cua ban la: {code}\nMa het han luc luc {expiresAt:HH:mm} UTC. Khong chia se ma nay voi bat ky ai.\n\nAura of Intimacy",
            IsBodyHtml = false
        };

        var smtpPassword = string.Concat(_options.SmtpPassword.Where(character => !char.IsWhiteSpace(character)));
        using var client = new SmtpClient(_options.SmtpHost, _options.SmtpPort)
        {
            EnableSsl = _options.UseSsl,
            Credentials = new NetworkCredential(_options.SmtpUserName, smtpPassword)
        };

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await client.SendMailAsync(message);
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Failed to deliver the Aura verification email through SMTP. Recipient: {RecipientEmail}",
                recipientEmail);
            throw;
        }
    }
}
