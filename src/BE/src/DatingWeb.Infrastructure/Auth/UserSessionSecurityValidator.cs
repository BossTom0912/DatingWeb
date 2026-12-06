using DatingWeb.Application.Auth;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace DatingWeb.Infrastructure.Auth;

public sealed class UserSessionSecurityValidator : IUserSessionSecurityValidator
{
    private readonly DatingWebDbContext _dbContext;
    private readonly IMemoryCache _memoryCache;
    private readonly JwtOptions _jwtOptions;

    private sealed record CachedSecurityState(string SecurityStamp, bool IsActive);

    public UserSessionSecurityValidator(
        DatingWebDbContext dbContext,
        IMemoryCache memoryCache,
        IOptions<JwtOptions> jwtOptions)
    {
        _dbContext = dbContext;
        _memoryCache = memoryCache;
        _jwtOptions = jwtOptions.Value;
    }

    public async Task<bool> IsSessionValidAsync(
        Guid userId,
        string securityStamp,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty || string.IsNullOrWhiteSpace(securityStamp))
        {
            return false;
        }

        var cacheKey = GetCacheKey(userId);
        if (_jwtOptions.SecurityStampCacheSeconds > 0
            && _memoryCache.TryGetValue<CachedSecurityState>(cacheKey, out var cached)
            && cached is not null)
        {
            return cached.IsActive
                && string.Equals(cached.SecurityStamp, securityStamp, StringComparison.Ordinal);
        }

        var userState = await _dbContext.Users
            .AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new { user.SecurityStamp, user.IsDeleted, user.Status })
            .SingleOrDefaultAsync(cancellationToken);

        var isActive = userState is not null && !userState.IsDeleted && userState.Status == UserStatus.Active;
        var currentStamp = userState?.SecurityStamp ?? string.Empty;

        if (_jwtOptions.SecurityStampCacheSeconds > 0 && isActive)
        {
            _memoryCache.Set(
                cacheKey,
                new CachedSecurityState(currentStamp, isActive),
                TimeSpan.FromSeconds(_jwtOptions.SecurityStampCacheSeconds));
        }

        return isActive && string.Equals(currentStamp, securityStamp, StringComparison.Ordinal);
    }

    public void InvalidateUser(Guid userId)
    {
        _memoryCache.Remove(GetCacheKey(userId));
    }

    private static string GetCacheKey(Guid userId) => $"auth:security-stamp:{userId:D}";
}
