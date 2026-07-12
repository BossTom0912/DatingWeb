using DatingWeb.Application.Auth;
using DatingWeb.Application.CoupleInvitations;
using DatingWeb.Application.Profile;
using DatingWeb.Domain.Entities;
using DatingWeb.Infrastructure.Auth;
using DatingWeb.Infrastructure.CoupleInvitations;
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
        services.AddScoped<IPasswordHashService, PasswordHashService>();
        services.AddScoped<ITokenService, TokenService>();
        services.AddScoped<IAuraIdGenerator, AuraIdGenerator>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IProfileService, ProfileService>();
        services.AddScoped<ICoupleInvitationService, CoupleInvitationService>();

        return services;
    }
}
