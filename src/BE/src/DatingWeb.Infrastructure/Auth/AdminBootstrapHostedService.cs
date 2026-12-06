using System.Text.Json;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Profile;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DatingWeb.Infrastructure.Auth;

public sealed class AdminBootstrapHostedService : IHostedService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptions<AdminBootstrapOptions> _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AdminBootstrapHostedService> _logger;

    public AdminBootstrapHostedService(
        IServiceScopeFactory scopeFactory,
        IOptions<AdminBootstrapOptions> options,
        TimeProvider timeProvider,
        ILogger<AdminBootstrapHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var opts = _options.Value;
        if (!opts.Enabled)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(opts.Email)
            || string.IsNullOrWhiteSpace(opts.UserName)
            || string.IsNullOrWhiteSpace(opts.Password))
        {
            _logger.LogWarning("AdminBootstrap is enabled but Email, UserName, or Password is missing. Skipping bootstrap.");
            return;
        }

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var passwordHashService = scope.ServiceProvider.GetRequiredService<IPasswordHashService>();
            var auraIdGenerator = scope.ServiceProvider.GetRequiredService<IAuraIdGenerator>();
            var auditWriter = scope.ServiceProvider.GetRequiredService<IAuditWriter>();

            var adminRole = await dbContext.Roles
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Code == AuthRoles.Admin, cancellationToken);

            if (adminRole is null)
            {
                _logger.LogWarning("AdminBootstrap skipped: ADMIN role not found in database.");
                return;
            }

            var hasActiveAdmin = await (
                from ur in dbContext.UserRoles.AsNoTracking()
                join u in dbContext.Users.AsNoTracking() on ur.UserId equals u.Id
                where ur.RoleId == adminRole.Id && !u.IsDeleted && u.Status == UserStatus.Active
                select ur.UserId)
                .AnyAsync(cancellationToken);

            if (hasActiveAdmin)
            {
                return;
            }

            var email = opts.Email.Trim();
            var normalizedEmail = email.ToUpperInvariant();
            var userName = opts.UserName.Trim();
            var normalizedUserName = userName.ToUpperInvariant();
            var displayName = string.IsNullOrWhiteSpace(opts.DisplayName) ? userName : opts.DisplayName.Trim();

            var existingUser = await dbContext.Users
                .FirstOrDefaultAsync(
                    u => !u.IsDeleted && (u.NormalizedEmail == normalizedEmail || u.NormalizedUserName == normalizedUserName),
                    cancellationToken);

            var now = _timeProvider.GetUtcNow().UtcDateTime;

            if (existingUser is not null)
            {
                var alreadyHasRole = await dbContext.UserRoles
                    .AnyAsync(ur => ur.UserId == existingUser.Id && ur.RoleId == adminRole.Id, cancellationToken);
                if (!alreadyHasRole)
                {
                    dbContext.UserRoles.Add(UserRole.Create(existingUser.Id, adminRole.Id, null, now));
                    auditWriter.Stage(
                        null,
                        "AdminBootstrap.RoleGranted",
                        "User",
                        existingUser.Id,
                        null,
                        JsonSerializer.Serialize(new { Role = AuthRoles.Admin, existingUser.Email }),
                        eventId: Guid.NewGuid());
                    await dbContext.SaveChangesAsync(cancellationToken);
                    _logger.LogInformation("AdminBootstrap granted ADMIN role to existing user {UserId}.", existingUser.Id);
                }

                return;
            }

            var user = User.Create(
                email,
                normalizedEmail,
                userName,
                normalizedUserName,
                string.Empty,
                now);
            user.SetPasswordHash(passwordHashService.HashPassword(user, opts.Password));
            user.ConfirmEmail(now);

            var auraId = await auraIdGenerator.GenerateUniqueAuraIdAsync(cancellationToken)
                ?? throw new InvalidOperationException("Could not generate a unique Aura ID for initial ADMIN account.");
            var profile = UserProfile.Create(user.Id, displayName, auraId, now);
            var notifSetting = NotificationSetting.Create(user.Id);
            var userRole = UserRole.Create(user.Id, adminRole.Id, null, now);

            dbContext.Users.Add(user);
            dbContext.UserProfiles.Add(profile);
            dbContext.NotificationSettings.Add(notifSetting);
            dbContext.UserRoles.Add(userRole);

            auditWriter.Stage(
                null,
                "AdminBootstrap.Created",
                "User",
                user.Id,
                null,
                JsonSerializer.Serialize(new { user.Email, user.UserName, Role = AuthRoles.Admin }),
                eventId: Guid.NewGuid());

            await dbContext.SaveChangesAsync(cancellationToken);
            _logger.LogInformation("AdminBootstrap created initial ADMIN account {UserId}.", user.Id);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "AdminBootstrap failed while ensuring initial ADMIN account.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
