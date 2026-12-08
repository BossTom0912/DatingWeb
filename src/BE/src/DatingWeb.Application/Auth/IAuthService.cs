using DatingWeb.Application.Common;
using DatingWeb.Contracts.Auth;

namespace DatingWeb.Application.Auth;

public interface IAuthService
{
    Task<ApplicationResult<EmailVerificationDispatchResponse>> RegisterAsync(
        RegisterRequest request,
        CancellationToken cancellationToken);

    Task<ApplicationResult<AuthTokenResponse>> VerifyEmailAsync(
        VerifyEmailRequest request,
        string? deviceInfo,
        string? ipAddress,
        CancellationToken cancellationToken);

    Task<ApplicationResult<EmailVerificationDispatchResponse>> ResendEmailVerificationAsync(
        ResendEmailVerificationRequest request,
        CancellationToken cancellationToken);

    Task<ApplicationResult<AuthTokenResponse>> LoginAsync(
        LoginRequest request,
        string? deviceInfo,
        string? ipAddress,
        CancellationToken cancellationToken);

    Task<ApplicationResult<AuthTokenResponse>> RefreshAsync(
        RefreshTokenRequest request,
        string? deviceInfo,
        string? ipAddress,
        CancellationToken cancellationToken);

    Task<ApplicationResult<LogoutResponse>> LogoutAsync(
        Guid userId,
        LogoutRequest request,
        CancellationToken cancellationToken);

    Task<ApplicationResult<LogoutAllResponse>> LogoutAllAsync(
        Guid userId,
        CancellationToken cancellationToken);

    Task<ApplicationResult<PasswordResetDispatchResponse>> ForgotPasswordAsync(
        ForgotPasswordRequest request,
        CancellationToken cancellationToken);

    Task<ApplicationResult<PasswordResetResponse>> ResetPasswordAsync(
        ResetPasswordRequest request,
        CancellationToken cancellationToken);

    Task<ApplicationResult<ChangePasswordResponse>> ChangePasswordAsync(
        Guid userId,
        ChangePasswordRequest request,
        CancellationToken cancellationToken);
}
