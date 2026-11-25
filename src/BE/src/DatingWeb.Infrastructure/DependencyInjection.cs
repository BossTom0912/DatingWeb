using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Couples;
using DatingWeb.Application.CoupleInvitations;
using DatingWeb.Application.Profile;
using DatingWeb.Domain.Entities;
using DatingWeb.Infrastructure.Auth;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.CoupleInvitations;
using DatingWeb.Infrastructure.Couples;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.Infrastructure.Profile;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DatingWeb.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
        services.Configure<AuthOptions>(configuration.GetSection(AuthOptions.SectionName));
        services.Configure<EmailVerificationOptions>(configuration.GetSection(EmailVerificationOptions.SectionName));
        services.AddOptions<CoupleDisconnectionOptions>()
            .Bind(configuration.GetSection(CoupleDisconnectionOptions.SectionName))
            .Validate(options => options.MinReasonLength > 0, "CoupleDisconnection:MinReasonLength must be positive.")
            .Validate(options => options.MaxReasonLength >= options.MinReasonLength, "CoupleDisconnection:MaxReasonLength must not be smaller than MinReasonLength.")
            .Validate(options => options.PartnerResponseHours > 0, "CoupleDisconnection:PartnerResponseHours must be positive.")
            .Validate(options => options.RequestExpiryDays > 0, "CoupleDisconnection:RequestExpiryDays must be positive.")
            .Validate(options => options.AdminRejectCooldownDays > 0, "CoupleDisconnection:AdminRejectCooldownDays must be positive.")
            .ValidateOnStart();

        var connectionString = configuration.GetConnectionString("DefaultConnection");

        services.AddDbContext<DatingWebDbContext>(options =>
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    "ConnectionStrings:DefaultConnection is not configured. Use appsettings.Local.json or user secrets for local development.");
            }

            options.UseSqlServer(connectionString);
        });

        services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
        services.AddScoped<IPasswordHasher<PendingRegistration>, PasswordHasher<PendingRegistration>>();
        services.AddScoped<IPasswordHashService, PasswordHashService>();
        services.AddScoped<IEmailSender, SmtpEmailSender>();
        services.AddScoped<ITokenService, TokenService>();
        services.AddScoped<IAuraIdGenerator, AuraIdGenerator>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IProfileService, ProfileService>();
        services.AddScoped<ICoupleInvitationService, CoupleInvitationService>();
        services.AddScoped<ICoupleService, CoupleService>();
        services.AddScoped<ICoupleDisconnectionExpiryProcessor, CoupleDisconnectionExpiryProcessor>();
        services.AddHostedService<CoupleDisconnectionExpiryWorker>();

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IDbExceptionMapper, DbExceptionMapper>();
        services.AddScoped<ICoupleAccessGuard, CoupleAccessGuard>();
        services.AddScoped<ITransactionLockHelper, TransactionLockHelper>();
        services.AddScoped<IAuditWriter, AuditWriter>();
        services.AddScoped<INotificationWriter, NotificationWriter>();
        services.AddScoped<IIdempotencyService, IdempotencyService>();
        services.AddScoped<ISqlMigrationRunner, SqlMigrationRunner>();

        return services;
    }
}
