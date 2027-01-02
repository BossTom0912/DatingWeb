using DatingWeb.Application.Admin;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Couples;
using DatingWeb.Application.CoupleInvitations;
using DatingWeb.Application.Dashboard;
using DatingWeb.Application.DatePlans;
using DatingWeb.Application.Files;
using DatingWeb.Application.Food;
using DatingWeb.Application.Manager;
using DatingWeb.Application.Memories;
using DatingWeb.Application.Notifications;
using DatingWeb.Application.PiggyBank;
using DatingWeb.Application.Profile;
using DatingWeb.Application.Reports;
using DatingWeb.Application.SupportTickets;
using DatingWeb.Domain.Entities;
using DatingWeb.Infrastructure.Admin;
using DatingWeb.Infrastructure.Auth;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.CoupleInvitations;
using DatingWeb.Infrastructure.Couples;
using DatingWeb.Infrastructure.Dashboard;
using DatingWeb.Infrastructure.DatePlans;
using DatingWeb.Infrastructure.Files;
using DatingWeb.Infrastructure.Food;
using DatingWeb.Infrastructure.Manager;
using DatingWeb.Infrastructure.Memories;
using DatingWeb.Infrastructure.Notifications;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.Infrastructure.PiggyBank;
using DatingWeb.Infrastructure.Profile;
using DatingWeb.Infrastructure.Reports;
using DatingWeb.Infrastructure.SupportTickets;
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
        services.AddOptions<AuthOptions>()
            .Bind(configuration.GetSection(AuthOptions.SectionName))
            .Validate(options => options.PasswordMinLength > 0, "Auth:PasswordMinLength must be positive.")
            .Validate(options => options.PasswordMaxLength >= options.PasswordMinLength, "Auth:PasswordMaxLength must not be smaller than PasswordMinLength.")
            .ValidateOnStart();
        services.AddOptions<EmailVerificationOptions>()
            .Bind(configuration.GetSection(EmailVerificationOptions.SectionName))
            .Validate(options => options.CodeLength is >= 4 and <= 8, "EmailVerification:CodeLength must be between 4 and 8.")
            .Validate(options => options.CodeExpiryMinutes > 0, "EmailVerification:CodeExpiryMinutes must be positive.")
            .Validate(options => options.ResendCooldownSeconds > 0, "EmailVerification:ResendCooldownSeconds must be positive.")
            .Validate(options => options.MaxFailedAttempts > 0, "EmailVerification:MaxFailedAttempts must be positive.")
            .Validate(options => options.SmtpPort is >= 1 and <= 65535, "EmailVerification:SmtpPort must be between 1 and 65535.")
            .Validate(
                options => options.SmtpTimeoutSeconds is >= EmailVerificationOptions.MinSmtpTimeoutSeconds and <= EmailVerificationOptions.MaxSmtpTimeoutSeconds,
                $"EmailVerification:SmtpTimeoutSeconds must be between {EmailVerificationOptions.MinSmtpTimeoutSeconds} and {EmailVerificationOptions.MaxSmtpTimeoutSeconds}.")
            .ValidateOnStart();
        services.AddOptions<PasswordResetOptions>()
            .Bind(configuration.GetSection(PasswordResetOptions.SectionName))
            .Validate(options => options.CodeLength is >= 4 and <= 8, "PasswordReset:CodeLength must be between 4 and 8.")
            .Validate(options => options.CodeExpiryMinutes > 0, "PasswordReset:CodeExpiryMinutes must be positive.")
            .Validate(options => options.ResendCooldownSeconds > 0, "PasswordReset:ResendCooldownSeconds must be positive.")
            .Validate(options => options.MaxFailedAttempts > 0, "PasswordReset:MaxFailedAttempts must be positive.")
            .ValidateOnStart();
        services.Configure<AdminBootstrapOptions>(configuration.GetSection(AdminBootstrapOptions.SectionName));
        services.AddOptions<CoupleDisconnectionOptions>()
            .Bind(configuration.GetSection(CoupleDisconnectionOptions.SectionName))
            .Validate(options => options.MinReasonLength > 0, "CoupleDisconnection:MinReasonLength must be positive.")
            .Validate(options => options.MaxReasonLength >= options.MinReasonLength, "CoupleDisconnection:MaxReasonLength must not be smaller than MinReasonLength.")
            .Validate(options => options.PartnerResponseHours > 0, "CoupleDisconnection:PartnerResponseHours must be positive.")
            .Validate(options => options.RequestExpiryDays > 0, "CoupleDisconnection:RequestExpiryDays must be positive.")
            .Validate(options => options.AdminRejectCooldownDays > 0, "CoupleDisconnection:AdminRejectCooldownDays must be positive.")
            .ValidateOnStart();

        services.AddOptions<FileStorageOptions>()
            .Bind(configuration.GetSection(FileStorageOptions.SectionName))
            .Validate(options => !string.IsNullOrWhiteSpace(options.Provider), "FileStorage:Provider must be configured.")
            .Validate(options => string.Equals(options.Provider, FileStorageProviders.Local, StringComparison.OrdinalIgnoreCase), "FileStorage:Provider only supports 'Local' in Phase 2.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.LocalRootPath), "FileStorage:LocalRootPath must be configured.")
            .Validate(options => options.MaxAvatarBytes > 0, "FileStorage:MaxAvatarBytes must be positive.")
            .Validate(options => options.MaxMemoryImageBytes > 0, "FileStorage:MaxMemoryImageBytes must be positive.")
            .Validate(options => options.MaxDatePlanCoverBytes > 0, "FileStorage:MaxDatePlanCoverBytes must be positive.")
            .Validate(options => options.MaxCoupleHeroBackgroundBytes > 0, "FileStorage:MaxCoupleHeroBackgroundBytes must be positive.")
            .Validate(options => options.MaxSupportAttachmentBytes > 0, "FileStorage:MaxSupportAttachmentBytes must be positive.")
            .Validate(options => options.MaxImagesPerMemory > 0, "FileStorage:MaxImagesPerMemory must be positive.")
            .Validate(options => options.AllowedExtensions is { Length: > 0 }, "FileStorage:AllowedExtensions must not be empty.")
            .Validate(options => options.AllowedContentTypes is { Length: > 0 }, "FileStorage:AllowedContentTypes must not be empty.")
            .ValidateOnStart();

        services.AddOptions<DatePlannerOptions>()
            .Bind(configuration.GetSection(DatePlannerOptions.SectionName))
            .Validate(options => options.TryResolveTimeZone(out _), "DatePlanner:TimeZoneId must be a valid system or IANA timezone identifier.")
            .ValidateOnStart();

        services.AddOptions<PiggyBankOptions>()
            .Bind(configuration.GetSection(PiggyBankOptions.SectionName))
            .ValidateOnStart();

        services.AddOptions<DashboardOptions>()
            .Bind(configuration.GetSection(DashboardOptions.SectionName))
            .Validate(options => options.UpcomingMilestoneWindowDays > 0, "Dashboard:UpcomingMilestoneWindowDays must be positive.")
            .Validate(options => options.MaxUpcomingMilestones > 0, "Dashboard:MaxUpcomingMilestones must be positive.")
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

        services.AddMemoryCache();
        services.AddHttpContextAccessor();
        services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
        services.AddScoped<IPasswordHasher<PendingRegistration>, PasswordHasher<PendingRegistration>>();
        services.AddScoped<IPasswordHasher<PasswordResetToken>, PasswordHasher<PasswordResetToken>>();
        services.AddScoped<IPasswordHashService, PasswordHashService>();
        services.AddScoped<IUserSessionSecurityValidator, UserSessionSecurityValidator>();
        services.AddScoped<IEmailSender, SmtpEmailSender>();
        services.AddScoped<ITokenService, TokenService>();
        services.AddScoped<IAuraIdGenerator, AuraIdGenerator>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IProfileService, ProfileService>();
        services.AddScoped<ICoupleInvitationService, CoupleInvitationService>();
        services.AddScoped<ICoupleService, CoupleService>();
        services.AddScoped<ICoupleDisconnectionExpiryProcessor, CoupleDisconnectionExpiryProcessor>();
        services.AddHostedService<CoupleDisconnectionExpiryWorker>();
        services.AddSingleton<IFileContentStore, LocalFileContentStore>();
        services.AddScoped<FileStorageService>();
        services.AddScoped<IFileStorageService>(sp => sp.GetRequiredService<FileStorageService>());
        services.AddScoped<IFileApplicationService>(sp => sp.GetRequiredService<FileStorageService>());
        services.AddScoped<IMemoryService, MemoryService>();
        services.AddSingleton<IFoodRouletteRandomizer, CryptoFoodRouletteRandomizer>();
        services.AddScoped<IFoodService, FoodService>();
        services.AddScoped<IDatePlanService, DatePlanService>();
        services.AddScoped<IPiggyBankService, PiggyBankService>();
        services.AddScoped<IDashboardService, DashboardService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<ISupportTicketService, SupportTicketService>();
        services.AddScoped<IManagerContentService, ManagerContentService>();
        services.AddScoped<IAdminService, AdminService>();

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IDbExceptionMapper, DbExceptionMapper>();
        services.AddScoped<IDatabaseReadinessProbe, DatabaseReadinessProbe>();
        services.AddScoped<ICoupleAccessGuard, CoupleAccessGuard>();
        services.AddScoped<ITransactionLockHelper, TransactionLockHelper>();
        services.AddScoped<IAuditWriter, AuditWriter>();
        services.AddScoped<IAppSettingReader, AppSettingReader>();
        services.AddScoped<INotificationWriter, NotificationWriter>();
        services.AddScoped<IIdempotencyService, IdempotencyService>();
        services.AddScoped<ISqlMigrationRunner, SqlMigrationRunner>();
        services.AddHostedService<AdminBootstrapHostedService>();

        return services;
    }
}
