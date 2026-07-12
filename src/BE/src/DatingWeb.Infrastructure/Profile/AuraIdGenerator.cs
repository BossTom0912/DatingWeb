using System.Security.Cryptography;
using DatingWeb.Application.Profile;
using DatingWeb.Infrastructure.Auth;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DatingWeb.Infrastructure.Profile;

public sealed class AuraIdGenerator : IAuraIdGenerator
{
    private readonly DatingWebDbContext _dbContext;
    private readonly AuthOptions _authOptions;

    public AuraIdGenerator(DatingWebDbContext dbContext, IOptions<AuthOptions> authOptions)
    {
        _dbContext = dbContext;
        _authOptions = authOptions.Value;
    }

    public async Task<string?> GenerateUniqueAuraIdAsync(CancellationToken cancellationToken)
    {
        var allowedCharacters = _authOptions.AuraIdAllowedCharacters
            .Where(character => !char.IsWhiteSpace(character))
            .Distinct()
            .ToArray();

        if (allowedCharacters.Length == 0 || _authOptions.AuraIdRandomLength <= 0)
        {
            return null;
        }

        for (var attempt = 0; attempt < _authOptions.AuraIdMaxGenerationAttempts; attempt++)
        {
            var auraId = $"{_authOptions.AuraIdPrefix}{RandomNumberGenerator.GetString(allowedCharacters, _authOptions.AuraIdRandomLength)}";
            var exists = await _dbContext.UserProfiles
                .AnyAsync(profile => profile.AuraId == auraId, cancellationToken);

            if (!exists)
            {
                return auraId;
            }
        }

        return null;
    }
}
