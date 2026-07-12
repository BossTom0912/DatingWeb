using DatingWeb.Application.Common;
using DatingWeb.Contracts.Auth;

namespace DatingWeb.Application.Auth;

public interface IAuthService
{
    Task<ApplicationResult<RegisterResponse>> RegisterAsync(
        RegisterRequest request,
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
}
