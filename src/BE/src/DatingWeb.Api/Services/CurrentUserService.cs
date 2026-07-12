using System.IdentityModel.Tokens.Jwt;
using DatingWeb.Application.Auth;

namespace DatingWeb.Api.Services;

public sealed class CurrentUserService : ICurrentUserService
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public CurrentUserService(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    public bool IsAuthenticated => _httpContextAccessor.HttpContext?.User.Identity?.IsAuthenticated == true;

    public Guid? UserId
    {
        get
        {
            var value = _httpContextAccessor.HttpContext?.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
            return Guid.TryParse(value, out var userId) ? userId : null;
        }
    }

    public string? Email => _httpContextAccessor.HttpContext?.User.FindFirst(JwtRegisteredClaimNames.Email)?.Value;

    public string? UserName => _httpContextAccessor.HttpContext?.User.FindFirst("user_name")?.Value;

    public IReadOnlyCollection<string> Roles => GetClaimValues("role");

    public IReadOnlyCollection<string> Permissions => GetClaimValues("permission");

    private IReadOnlyCollection<string> GetClaimValues(string claimType)
    {
        return _httpContextAccessor.HttpContext?.User.FindAll(claimType)
            .Select(claim => claim.Value)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray() ?? Array.Empty<string>();
    }
}
