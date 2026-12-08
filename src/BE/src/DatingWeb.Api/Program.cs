using DatingWeb.Api.Extensions;
using DatingWeb.Api.Hubs;
using DatingWeb.Api.Middleware;
using DatingWeb.Api.Services;
using DatingWeb.Application;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Contracts.Common;
using DatingWeb.Infrastructure;
using Microsoft.OpenApi.Models;

const string FrontendCorsPolicy = "FrontendCorsPolicy";

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options =>
{
    options.AddServerHeader = false;
});

builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();

if (builder.Environment.IsDevelopment())
{
    builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);
    builder.Configuration.AddEnvironmentVariables();
}

builder.Services.AddDatingWebSecurityHardening(builder.Configuration, builder.Environment);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "DatingWeb API",
        Version = "v1",
        Description = "DatingWeb backend API for authentication, profile, Aura ID, and couple invitations."
    });

    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Description = "Enter a valid JWT access token. Example: Bearer eyJhbGciOi...",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT"
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});
builder.Services.AddCors(options =>
{
    options.AddPolicy(FrontendCorsPolicy, policy =>
    {
        var allowedOrigins = builder.Configuration
            .GetSection("Cors:AllowedOrigins")
            .Get<string[]>() ?? [];

        // Vite chooses the next available port when 3000 is already occupied.
        // Keep these origins development-only so local FE startup does not fail on CORS.
        if (builder.Environment.IsDevelopment())
        {
            allowedOrigins = allowedOrigins
                .Concat([
                    "http://localhost:3000",
                    "http://127.0.0.1:3000",
                    "http://localhost:3001",
                    "http://127.0.0.1:3001"
                ])
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        policy
            .WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .WithExposedHeaders("X-Cache-Lookup", "Retry-After");

        if (allowedOrigins.Length > 0)
        {
            policy.AllowCredentials();
        }
    });
});
builder.Services.AddSignalR();
builder.Services.AddSingleton<DatingWeb.Application.Common.IRealtimeCoupleNotifier, SignalRRealtimeCoupleNotifier>();
builder.Services.AddDatingWebAuthentication(builder.Configuration);
builder.Services.AddDatingWebAuthorization();
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

var app = builder.Build();

app.UseForwardedHeaders();
app.UseDatingWebSecurityHeaders();

app.UseExceptionHandler(exceptionHandlerApp =>
{
    exceptionHandlerApp.Run(async context =>
    {
        if (context.Response.HasStarted)
        {
            return;
        }

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/json";
        SecurityHeadersMiddleware.ApplySecurityHeaders(context.Response.Headers);
        const string message = "An unexpected error occurred.";
        await context.Response.WriteAsJsonAsync(
            ApiResponse<object>.Failure(
                message,
                [new ApiError(ErrorCodes.CommonUnexpectedError, message)]));
    });
});

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "DatingWeb API v1");
        options.RoutePrefix = "swagger";
    });
}

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseCors(FrontendCorsPolicy);

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();
app.MapHub<CoupleSyncHub>(CoupleSyncHub.HubRoute);

app.Run();

public partial class Program { }

