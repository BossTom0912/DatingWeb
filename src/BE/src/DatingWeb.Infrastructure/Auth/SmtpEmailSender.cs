using System.Net;
using System.Net.Mail;
using System.Text;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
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
        EnsureSmtpConfigured();

        var utcExpiresAt = UtcDateTimeHelper.NormalizeUtc(expiresAt);
        using var message = new MailMessage(
            new MailAddress(_options.SenderEmail, _options.SenderName, Encoding.UTF8),
            new MailAddress(recipientEmail))
        {
            Subject = "Mã xác nhận tài khoản Aura of Intimacy",
            Body = $"Chào {displayName},\n\nMã xác nhận của bạn là: {code}\nMã hết hạn lúc {utcExpiresAt:HH:mm} UTC. Không chia sẻ mã này với bất kỳ ai.\n\nAura of Intimacy",
            SubjectEncoding = Encoding.UTF8,
            BodyEncoding = Encoding.UTF8,
            IsBodyHtml = false
        };

        await SendMailInternalAsync(
            message,
            "Failed to deliver the Aura verification email through SMTP.",
            cancellationToken);
    }

    public async Task SendPasswordResetCodeAsync(
        string recipientEmail,
        string displayName,
        string code,
        DateTime expiresAt,
        CancellationToken cancellationToken)
    {
        EnsureSmtpConfigured();

        var utcExpiresAt = UtcDateTimeHelper.NormalizeUtc(expiresAt);
        using var message = new MailMessage(
            new MailAddress(_options.SenderEmail, _options.SenderName, Encoding.UTF8),
            new MailAddress(recipientEmail))
        {
            Subject = "Mã đặt lại mật khẩu Aura of Intimacy",
            Body = $"Chào {displayName},\n\nMã đặt lại mật khẩu tài khoản Aura of Intimacy của bạn là: {code}\nMã có hiệu lực đến {utcExpiresAt:yyyy-MM-dd HH:mm:ss} UTC.\nTuyệt đối không chia sẻ mã này với bất kỳ ai. Nếu bạn không yêu cầu đặt lại mật khẩu, vui lòng bỏ qua email này.\n\nAura of Intimacy",
            SubjectEncoding = Encoding.UTF8,
            BodyEncoding = Encoding.UTF8,
            IsBodyHtml = false
        };

        await SendMailInternalAsync(
            message,
            "Failed to deliver the Aura password reset email through SMTP.",
            cancellationToken);
    }

    private void EnsureSmtpConfigured()
    {
        if (string.IsNullOrWhiteSpace(_options.SmtpHost)
            || string.IsNullOrWhiteSpace(_options.SmtpUserName)
            || string.IsNullOrWhiteSpace(_options.SmtpPassword)
            || string.IsNullOrWhiteSpace(_options.SenderEmail))
        {
            throw new InvalidOperationException("EmailVerification SMTP settings are incomplete.");
        }
    }

    private async Task SendMailInternalAsync(
        MailMessage message,
        string failureLogMessage,
        CancellationToken cancellationToken)
    {
        var timeoutSeconds = _options.SmtpTimeoutSeconds > 0 ? _options.SmtpTimeoutSeconds : 15;
        var smtpPassword = string.Concat(_options.SmtpPassword.Where(character => !char.IsWhiteSpace(character)));
        using var client = new SmtpClient(_options.SmtpHost, _options.SmtpPort)
        {
            EnableSsl = _options.UseSsl,
            Credentials = new NetworkCredential(_options.SmtpUserName, smtpPassword),
            Timeout = timeoutSeconds * 1000
        };

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await client.SendMailAsync(message, timeoutCts.Token);
        }
        catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested)
        {
            _logger.LogDebug(exception, "SMTP delivery was canceled by the caller.");
            throw;
        }
        catch (OperationCanceledException exception)
        {
            var timeoutException = new TimeoutException($"SMTP delivery timed out after {timeoutSeconds}s.", exception);
            _logger.LogError(timeoutException, failureLogMessage);
            throw timeoutException;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, failureLogMessage);
            throw;
        }
    }
}
