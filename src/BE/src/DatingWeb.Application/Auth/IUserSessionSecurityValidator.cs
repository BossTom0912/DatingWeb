namespace DatingWeb.Application.Auth;

public interface IUserSessionSecurityValidator
{
    Task<bool> IsSessionValidAsync(Guid userId, string securityStamp, CancellationToken cancellationToken = default);
    void InvalidateUser(Guid userId);
}
