using DatingWeb.Domain.Entities;

namespace DatingWeb.Application.Auth;

public interface ITokenService
{
    GeneratedAccessToken GenerateAccessToken(
        User user,
        string? displayName,
        IReadOnlyCollection<string> roles,
        IReadOnlyCollection<string> permissions);

    string GenerateRefreshToken();

    string HashRefreshToken(string refreshToken);
}
