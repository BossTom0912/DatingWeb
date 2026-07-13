namespace DatingWeb.Application.Auth;

public interface IEmailSender
{
    Task SendEmailVerificationCodeAsync(
        string recipientEmail,
        string displayName,
        string code,
        DateTime expiresAt,
        CancellationToken cancellationToken);
}
