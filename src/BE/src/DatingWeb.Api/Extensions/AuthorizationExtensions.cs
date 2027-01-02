using System.IdentityModel.Tokens.Jwt;
using System.Text;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Contracts.Common;
using DatingWeb.Infrastructure.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

namespace DatingWeb.Api.Extensions;

public static class AuthorizationExtensions
{
    public static IServiceCollection AddDatingWebAuthentication(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var jwtOptions = configuration
            .GetSection(JwtOptions.SectionName)
            .Get<JwtOptions>() ?? new JwtOptions();

        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwtOptions.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwtOptions.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = CreateSecurityKey(jwtOptions),
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(jwtOptions.ClockSkewSeconds),
                    NameClaimType = "name",
                    RoleClaimType = "role"
                };
                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        var accessToken = context.Request.Query["access_token"];
                        if (!string.IsNullOrEmpty(accessToken)
                            && context.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                        {
                            context.Token = accessToken;
                        }

                        return Task.CompletedTask;
                    },
                    OnTokenValidated = async context =>
                    {
                        var rawUserId = context.Principal?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
                        var securityStamp = context.Principal?.FindFirst(AuthClaimTypes.SecurityStamp)?.Value;

                        if (!Guid.TryParse(rawUserId, out var userId) || string.IsNullOrWhiteSpace(securityStamp))
                        {
                            context.Fail("Access token security stamp is missing or invalid.");
                            return;
                        }

                        var validator = context.HttpContext.RequestServices.GetRequiredService<IUserSessionSecurityValidator>();
                        var isValid = await validator.IsSessionValidAsync(userId, securityStamp, context.HttpContext.RequestAborted);
                        if (!isValid)
                        {
                            context.Fail("Access token has been revoked or user account is inactive.");
                        }
                    },
                    OnChallenge = async context =>
                    {
                        context.HandleResponse();

                        var hasToken = context.Request.Headers.Authorization.Count > 0
                            || (context.Request.Path.StartsWithSegments("/hubs")
                                && !string.IsNullOrWhiteSpace(context.Request.Query["access_token"]));
                        var code = hasToken
                            ? ErrorCodes.AuthAccessTokenInvalid
                            : ErrorCodes.AuthAccessTokenMissing;
                        var message = hasToken
                            ? "Access token is invalid or expired."
                            : "Access token is required.";

                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        await context.Response.WriteAsJsonAsync(
                            ApiResponse<object>.Failure(message, [new ApiError(code, message)]));
                    },
                    OnForbidden = async context =>
                    {
                        const string message = "You do not have permission to access this resource.";
                        context.Response.StatusCode = StatusCodes.Status403Forbidden;
                        await context.Response.WriteAsJsonAsync(
                            ApiResponse<object>.Failure(message, [new ApiError(ErrorCodes.AuthPermissionRequired, message)]));
                    }
                };
            });

        return services;
    }

    public static IServiceCollection AddDatingWebAuthorization(this IServiceCollection services)
    {
        services.AddAuthorization(options =>
        {
            foreach (var policyName in AuthorizationPolicyNames.All)
            {
                options.AddPolicy(policyName, policy =>
                {
                    policy.RequireAuthenticatedUser();
                    policy.RequireClaim("permission", policyName);
                });
            }
        });

        return services;
    }

    private static SymmetricSecurityKey CreateSecurityKey(JwtOptions jwtOptions)
    {
        if (string.IsNullOrWhiteSpace(jwtOptions.SigningKey))
        {
            throw new InvalidOperationException("Jwt:SigningKey is not configured.");
        }

        var keyBytes = Encoding.UTF8.GetBytes(jwtOptions.SigningKey);
        if (keyBytes.Length < 32)
        {
            throw new InvalidOperationException("Jwt:SigningKey must be at least 32 bytes for HMAC SHA-256.");
        }

        return new SymmetricSecurityKey(keyBytes);
    }
}
