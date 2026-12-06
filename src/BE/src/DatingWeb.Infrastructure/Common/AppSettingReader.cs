using System.Globalization;
using DatingWeb.Application.Common;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace DatingWeb.Infrastructure.Common;

public sealed class AppSettingReader : IAppSettingReader
{
    private const string CachePrefix = "AppSetting::";
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(60);

    private readonly DatingWebDbContext _dbContext;
    private readonly IMemoryCache _memoryCache;

    public AppSettingReader(DatingWebDbContext dbContext, IMemoryCache memoryCache)
    {
        _dbContext = dbContext;
        _memoryCache = memoryCache;
    }

    public async Task<int> GetIntAsync(
        string key,
        int fallback,
        int? min = null,
        int? max = null,
        CancellationToken cancellationToken = default)
    {
        var raw = await GetRawValueAsync(key, cancellationToken);
        if (!string.IsNullOrWhiteSpace(raw)
            && int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            if ((!min.HasValue || parsed >= min.Value) && (!max.HasValue || parsed <= max.Value))
            {
                return parsed;
            }
        }

        return fallback;
    }

    public async Task<bool> GetBoolAsync(
        string key,
        bool fallback,
        CancellationToken cancellationToken = default)
    {
        var raw = await GetRawValueAsync(key, cancellationToken);
        if (!string.IsNullOrWhiteSpace(raw) && bool.TryParse(raw.Trim(), out var parsed))
        {
            return parsed;
        }

        return fallback;
    }

    public async Task<string> GetStringAsync(
        string key,
        string fallback,
        CancellationToken cancellationToken = default)
    {
        var raw = await GetRawValueAsync(key, cancellationToken);
        return string.IsNullOrWhiteSpace(raw) ? fallback : raw.Trim();
    }

    public void InvalidateKey(string key)
    {
        if (!string.IsNullOrWhiteSpace(key))
        {
            _memoryCache.Remove(CachePrefix + key.Trim());
        }
    }

    private async Task<string?> GetRawValueAsync(string key, CancellationToken cancellationToken)
    {
        var normalizedKey = key.Trim();
        var cacheKey = CachePrefix + normalizedKey;

        if (_memoryCache.TryGetValue(cacheKey, out CachedSettingValue? cached) && cached is not null)
        {
            return cached.Value;
        }

        var value = await _dbContext.AppSettings
            .AsNoTracking()
            .Where(s => s.Key == normalizedKey)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(cancellationToken);

        _memoryCache.Set(cacheKey, new CachedSettingValue(value), CacheTtl);
        return value;
    }

    private sealed record CachedSettingValue(string? Value);
}
