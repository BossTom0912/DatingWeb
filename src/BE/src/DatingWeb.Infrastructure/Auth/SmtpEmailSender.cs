using System.Globalization;
using System.Text;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Text;

namespace DatingWeb.Infrastructure.Auth;

public sealed class SmtpEmailSender : IEmailSender
{
    private readonly EmailVerificationOptions _options;
    private readonly ILogger<SmtpEmailSender> _logger;
    private readonly Func<SmtpClient> _clientFactory;

    public SmtpEmailSender(
        IOptions<EmailVerificationOptions> options,
        ILogger<SmtpEmailSender> logger)
        : this(options, logger, null)
    {
    }

    internal SmtpEmailSender(
        IOptions<EmailVerificationOptions> options,
        ILogger<SmtpEmailSender> logger,
        Func<SmtpClient>? clientFactory)
    {
        _options = options.Value;
        _logger = logger;
        _clientFactory = clientFactory ?? (static () => new SmtpClient());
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
        var body = $"Chào {displayName},\n\nMã xác nhận của bạn là: {code}\nMã hết hạn lúc {utcExpiresAt:HH:mm} UTC. Không chia sẻ mã này với bất kỳ ai.\n\nAura of Intimacy";
        using var message = CreateMessage(
            recipientEmail,
            "Mã xác nhận tài khoản Aura of Intimacy",
            body);

        await SendMailInternalAsync(
            message,
            recipientEmail,
            code,
            "verification",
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
        var body = $"Chào {displayName},\n\nMã đặt lại mật khẩu tài khoản Aura of Intimacy của bạn là: {code}\nMã có hiệu lực đến {utcExpiresAt:yyyy-MM-dd HH:mm:ss} UTC.\nTuyệt đối không chia sẻ mã này với bất kỳ ai. Nếu bạn không yêu cầu đặt lại mật khẩu, vui lòng bỏ qua email này.\n\nAura of Intimacy";
        using var message = CreateMessage(
            recipientEmail,
            "Mã đặt lại mật khẩu Aura of Intimacy",
            body);

        await SendMailInternalAsync(
            message,
            recipientEmail,
            code,
            "password-reset",
            cancellationToken);
    }

    /// <summary>
    /// Masks an email address before logging so raw recipient PII is never written to logs.
    /// </summary>
    public static string MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return "[redacted]";
        }

        var trimmed = email.Trim();
        var atIndex = trimmed.IndexOf('@');
        if (atIndex <= 0 || atIndex != trimmed.LastIndexOf('@') || atIndex == trimmed.Length - 1)
        {
            return "***";
        }

        var localPart = trimmed[..atIndex];
        var domainPart = trimmed[(atIndex + 1)..];
        if (string.IsNullOrWhiteSpace(localPart) || string.IsNullOrWhiteSpace(domainPart))
        {
            return "***";
        }

        return localPart.Length == 1
            ? $"***@{domainPart}"
            : $"{localPart[0]}***@{domainPart}";
    }

    /// <summary>
    /// Resolves MailKit TLS negotiation mode for implicit SSL/TLS (port 465), STARTTLS (e.g. port 587), or plaintext.
    /// </summary>
    public static SecureSocketOptions ResolveSecureSocketOptions(int smtpPort, bool useSsl)
    {
        if (!useSsl)
        {
            return SecureSocketOptions.None;
        }

        return smtpPort == 465
            ? SecureSocketOptions.SslOnConnect
            : SecureSocketOptions.StartTls;
    }

    /// <summary>
    /// Resolves configured SMTP timeout seconds, falling back to the 15-second default when non-positive
    /// and clamping to [1, 120] seconds to prevent overflow or prolonged hangs.
    /// </summary>
    public static int ResolveTimeoutSeconds(int configuredTimeoutSeconds)
    {
        if (configuredTimeoutSeconds <= 0)
        {
            return EmailVerificationOptions.DefaultSmtpTimeoutSeconds;
        }

        return Math.Clamp(
            configuredTimeoutSeconds,
            EmailVerificationOptions.MinSmtpTimeoutSeconds,
            EmailVerificationOptions.MaxSmtpTimeoutSeconds);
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

    private MimeMessage CreateMessage(
        string recipientEmail,
        string subject,
        string body)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(Encoding.UTF8, _options.SenderName, _options.SenderEmail));
        message.To.Add(MailboxAddress.Parse(recipientEmail));
        message.Subject = subject;

        var textPart = new TextPart(TextFormat.Plain);
        textPart.SetText(Encoding.UTF8, body);
        message.Body = textPart;

        return message;
    }

    private async Task SendMailInternalAsync(
        MimeMessage message,
        string recipientEmail,
        string code,
        string deliveryKind,
        CancellationToken cancellationToken)
    {
        var maskedRecipient = MaskEmail(recipientEmail);
        var timeoutSeconds = ResolveTimeoutSeconds(_options.SmtpTimeoutSeconds);
        var smtpPassword = string.Concat(_options.SmtpPassword.Where(static character => !char.IsWhiteSpace(character)));
        var secureSocketOptions = ResolveSecureSocketOptions(_options.SmtpPort, _options.UseSsl);

        using var client = _clientFactory();
        client.Timeout = timeoutSeconds * 1000;

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            await client.ConnectAsync(_options.SmtpHost, _options.SmtpPort, secureSocketOptions, timeoutCts.Token);
            await client.AuthenticateAsync(_options.SmtpUserName, smtpPassword, timeoutCts.Token);
            await client.SendAsync(message, timeoutCts.Token);

            try
            {
                await client.DisconnectAsync(true, timeoutCts.Token);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception disconnectException)
            {
                var sanitizedDisconnectMessage = SanitizeSensitiveText(
                    disconnectException.Message,
                    recipientEmail,
                    maskedRecipient,
                    smtpPassword,
                    code);
                _logger.LogDebug(
                    "SMTP disconnect after {DeliveryKind} delivery failed for {RecipientEmail}. ErrorType={ErrorType} ErrorMessage={ErrorMessage}",
                    deliveryKind,
                    maskedRecipient,
                    disconnectException.GetType().Name,
                    sanitizedDisconnectMessage);
            }
        }
        catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested)
        {
            if (ExceptionContainsSensitiveData(exception, recipientEmail, smtpPassword, code))
            {
                var sanitizedMessage = SanitizeSensitiveText(
                    exception.Message,
                    recipientEmail,
                    maskedRecipient,
                    smtpPassword,
                    code);
                _logger.LogDebug(
                    "SMTP {DeliveryKind} delivery was canceled by the caller for {RecipientEmail}. ErrorType={ErrorType} ErrorMessage={ErrorMessage}",
                    deliveryKind,
                    maskedRecipient,
                    exception.GetType().Name,
                    sanitizedMessage);
                throw new OperationCanceledException(sanitizedMessage, cancellationToken);
            }

            _logger.LogDebug(
                exception,
                "SMTP {DeliveryKind} delivery was canceled by the caller for {RecipientEmail}.",
                deliveryKind,
                maskedRecipient);
            throw;
        }
        catch (OperationCanceledException exception)
        {
            throw HandleTimeoutFailure(
                exception,
                timeoutSeconds,
                deliveryKind,
                maskedRecipient,
                recipientEmail,
                smtpPassword,
                code,
                secureSocketOptions);
        }
        catch (TimeoutException exception)
        {
            throw HandleTimeoutFailure(
                exception,
                timeoutSeconds,
                deliveryKind,
                maskedRecipient,
                recipientEmail,
                smtpPassword,
                code,
                secureSocketOptions);
        }
        catch (Exception exception)
        {
            LogSafeError(
                exception,
                deliveryKind,
                maskedRecipient,
                recipientEmail,
                smtpPassword,
                code,
                secureSocketOptions);

            if (ExceptionContainsSensitiveData(exception, recipientEmail, smtpPassword, code))
            {
                throw CreateSanitizedException(
                    exception,
                    deliveryKind,
                    recipientEmail,
                    maskedRecipient,
                    smtpPassword,
                    code);
            }

            throw;
        }
    }

    private TimeoutException HandleTimeoutFailure(
        Exception rawException,
        int timeoutSeconds,
        string deliveryKind,
        string maskedRecipient,
        string recipientEmail,
        string smtpPassword,
        string code,
        SecureSocketOptions secureSocketOptions)
    {
        var timeoutMessage = $"SMTP delivery timed out after {timeoutSeconds}s.";
        var containsSensitive = ExceptionContainsSensitiveData(rawException, recipientEmail, smtpPassword, code);
        var timeoutException = containsSensitive
            ? new TimeoutException(timeoutMessage)
            : new TimeoutException(timeoutMessage, rawException);

        if (containsSensitive)
        {
            var sanitizedRawMessage = SanitizeSensitiveText(
                rawException.Message,
                recipientEmail,
                maskedRecipient,
                smtpPassword,
                code);
            _logger.LogError(
                "Failed to deliver the Aura {DeliveryKind} email through SMTP to {RecipientEmail} via {SmtpHost}:{SmtpPort} ({SecurityMode}). ErrorType={ErrorType} ErrorMessage={ErrorMessage}",
                deliveryKind,
                maskedRecipient,
                _options.SmtpHost,
                _options.SmtpPort,
                secureSocketOptions,
                nameof(TimeoutException),
                $"{timeoutMessage} ({rawException.GetType().Name}: {sanitizedRawMessage})");
        }
        else
        {
            LogSafeError(
                timeoutException,
                deliveryKind,
                maskedRecipient,
                recipientEmail,
                smtpPassword,
                code,
                secureSocketOptions);
        }

        return timeoutException;
    }

    private Exception CreateSanitizedException(
        Exception exception,
        string deliveryKind,
        string recipientEmail,
        string maskedRecipient,
        string smtpPassword,
        string code)
    {
        var sanitizedMessage = SanitizeSensitiveText(
            exception.Message,
            recipientEmail,
            maskedRecipient,
            smtpPassword,
            code);

        return exception switch
        {
            SmtpCommandException smtpCommandException => new SmtpCommandException(
                smtpCommandException.ErrorCode,
                smtpCommandException.StatusCode,
                sanitizedMessage),
            SmtpProtocolException => new SmtpProtocolException(sanitizedMessage),
            AuthenticationException => new AuthenticationException(sanitizedMessage),
            _ => new InvalidOperationException(
                $"SMTP {deliveryKind} delivery failed ({exception.GetType().Name}): {sanitizedMessage}")
        };
    }

    private void LogSafeError(
        Exception exception,
        string deliveryKind,
        string maskedRecipient,
        string recipientEmail,
        string smtpPassword,
        string code,
        SecureSocketOptions secureSocketOptions)
    {
        if (!ExceptionContainsSensitiveData(exception, recipientEmail, smtpPassword, code))
        {
            _logger.LogError(
                exception,
                "Failed to deliver the Aura {DeliveryKind} email through SMTP to {RecipientEmail} via {SmtpHost}:{SmtpPort} ({SecurityMode}).",
                deliveryKind,
                maskedRecipient,
                _options.SmtpHost,
                _options.SmtpPort,
                secureSocketOptions);
            return;
        }

        // Scrub raw email, SMTP password, or OTP if echoed by the remote SMTP server before logging.
        var sanitizedMessage = SanitizeSensitiveText(
            exception.Message,
            recipientEmail,
            maskedRecipient,
            smtpPassword,
            code);

        _logger.LogError(
            "Failed to deliver the Aura {DeliveryKind} email through SMTP to {RecipientEmail} via {SmtpHost}:{SmtpPort} ({SecurityMode}). ErrorType={ErrorType} ErrorMessage={ErrorMessage}",
            deliveryKind,
            maskedRecipient,
            _options.SmtpHost,
            _options.SmtpPort,
            secureSocketOptions,
            exception.GetType().Name,
            sanitizedMessage);
    }

    private bool ExceptionContainsSensitiveData(
        Exception exception,
        string recipientEmail,
        string smtpPassword,
        string code)
    {
        if (ContainsSensitiveData(exception.ToString(), recipientEmail, smtpPassword, code))
        {
            return true;
        }

        var visited = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<Exception>();
        stack.Push(exception);

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if (!visited.Add(current))
            {
                continue;
            }

            if (ContainsSensitiveData(current.Message, recipientEmail, smtpPassword, code))
            {
                return true;
            }

            if (current is SmtpCommandException smtpCommandException
                && smtpCommandException.Mailbox is not null
                && ContainsSensitiveData(smtpCommandException.Mailbox.ToString(), recipientEmail, smtpPassword, code))
            {
                return true;
            }

            if (current is AggregateException aggregateException)
            {
                foreach (var inner in aggregateException.InnerExceptions)
                {
                    if (inner is not null)
                    {
                        stack.Push(inner);
                    }
                }
            }
            else if (current.InnerException is not null)
            {
                stack.Push(current.InnerException);
            }
        }

        return false;
    }

    private bool ContainsSensitiveData(
        string text,
        string recipientEmail,
        string smtpPassword,
        string code)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(recipientEmail)
            && text.Contains(recipientEmail.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrEmpty(_options.SmtpPassword)
            && text.Contains(_options.SmtpPassword, StringComparison.Ordinal))
        {
            return true;
        }

        if (!string.IsNullOrEmpty(smtpPassword)
            && text.Contains(smtpPassword, StringComparison.Ordinal))
        {
            return true;
        }

        var portText = _options.SmtpPort.ToString(CultureInfo.InvariantCulture);
        return !string.IsNullOrWhiteSpace(code)
            && code.Length >= 4
            && !string.Equals(code, portText, StringComparison.Ordinal)
            && text.Contains(code, StringComparison.Ordinal);
    }

    private string SanitizeSensitiveText(
        string text,
        string recipientEmail,
        string maskedRecipient,
        string smtpPassword,
        string code)
    {
        var sanitized = text;

        if (!string.IsNullOrWhiteSpace(recipientEmail))
        {
            sanitized = sanitized.Replace(recipientEmail.Trim(), maskedRecipient, StringComparison.OrdinalIgnoreCase);
        }

        if (!string.IsNullOrEmpty(_options.SmtpPassword))
        {
            sanitized = sanitized.Replace(_options.SmtpPassword, "[redacted]", StringComparison.Ordinal);
        }

        if (!string.IsNullOrEmpty(smtpPassword))
        {
            sanitized = sanitized.Replace(smtpPassword, "[redacted]", StringComparison.Ordinal);
        }

        var portText = _options.SmtpPort.ToString(CultureInfo.InvariantCulture);
        if (!string.IsNullOrWhiteSpace(code)
            && code.Length >= 4
            && !string.Equals(code, portText, StringComparison.Ordinal))
        {
            sanitized = sanitized.Replace(code, "[redacted]", StringComparison.Ordinal);
        }

        return sanitized;
    }
}
