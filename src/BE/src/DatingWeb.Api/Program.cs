using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using DatingWeb.Api.Extensions;
using DatingWeb.Api.Hubs;
using DatingWeb.Api.Middleware;
using DatingWeb.Api.Services;
using DatingWeb.Application;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Files;
using DatingWeb.Contracts.Common;
using DatingWeb.Infrastructure;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Models;
using Serilog;
using Serilog.Context;
using Serilog.Events;
using Serilog.Formatting.Compact;

const string FrontendCorsPolicy = "FrontendCorsPolicy";
const long DefaultApiMaxRequestBodyBytes = 2L * 1024L * 1024L;
const long MultipartOverheadBytes = 1024L * 1024L;
const long MaxConfigurableUploadBytes = 50L * 1024L * 1024L;

var builder = WebApplication.CreateBuilder(args);

var startupFileStorageOptions = builder.Configuration
    .GetSection(FileStorageOptions.SectionName)
    .Get<FileStorageOptions>() ?? new FileStorageOptions();
var staticMaxPurposeBytes = new[]
{
    startupFileStorageOptions.MaxAvatarBytes,
    startupFileStorageOptions.MaxMemoryImageBytes,
    startupFileStorageOptions.MaxDatePlanCoverBytes,
    startupFileStorageOptions.MaxCoupleHeroBackgroundBytes,
    startupFileStorageOptions.MaxSupportAttachmentBytes
}.Max();
var maxUploadRequestBodyBytes = Math.Max(MaxConfigurableUploadBytes, staticMaxPurposeBytes) + MultipartOverheadBytes;

builder.WebHost.ConfigureKestrel(options =>
{
    options.AddServerHeader = false;
    options.Limits.MaxRequestBodySize = DefaultApiMaxRequestBodyBytes;
});

if (builder.Environment.IsDevelopment())
{
    builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);
    builder.Configuration.AddEnvironmentVariables();
}

builder.Logging.ClearProviders();
builder.Host.UseSerilog(
    (context, services, loggerConfiguration) =>
    {
        loggerConfiguration
            .ReadFrom.Configuration(context.Configuration)
            .ReadFrom.Services(services)
            .Enrich.FromLogContext();

        if (!context.Configuration.GetSection("Serilog:WriteTo").GetChildren().Any())
        {
            loggerConfiguration.WriteTo.Console(new CompactJsonFormatter());
        }
    },
    preserveStaticLogger: true,
    writeToProviders: true);

builder.Services.AddDatingWebSecurityHardening(builder.Configuration, builder.Environment);
builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = maxUploadRequestBodyBytes;
});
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
            .WithExposedHeaders("X-Cache-Lookup", "Retry-After", CorrelationIdConstants.HeaderName);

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
app.UseDatingWebCorrelationId();
app.UseDatingWebSecurityHeaders();

app.UseSerilogRequestLogging(options =>
{
    options.Logger = app.Services.GetRequiredService<Serilog.ILogger>();
    options.MessageTemplate = "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0000} ms";
    options.GetLevel = (httpContext, _, ex) =>
    {
        if (ex is not null || httpContext.Response.StatusCode >= StatusCodes.Status500InternalServerError)
        {
            return LogEventLevel.Error;
        }

        if (httpContext.Response.StatusCode >= StatusCodes.Status400BadRequest)
        {
            return LogEventLevel.Warning;
        }

        if (HttpMethods.IsGet(httpContext.Request.Method)
            && httpContext.Request.Path.Equals("/api/health", StringComparison.OrdinalIgnoreCase))
        {
            return LogEventLevel.Verbose;
        }

        return LogEventLevel.Information;
    };
    options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
    {
        if (httpContext.Items.TryGetValue(CorrelationIdConstants.HttpContextItemKey, out var correlationIdObj)
            && correlationIdObj is Guid correlationId
            && correlationId != Guid.Empty)
        {
            diagnosticContext.Set(CorrelationIdConstants.LogPropertyName, correlationId.ToString("D"));
        }

        var rawUserId = httpContext.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
            ?? httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (httpContext.User.Identity?.IsAuthenticated == true && Guid.TryParse(rawUserId, out var userId))
        {
            diagnosticContext.Set("UserId", userId.ToString("D"));
        }

        diagnosticContext.Set("RequestMethod", httpContext.Request.Method);
        diagnosticContext.Set("RequestPath", httpContext.Request.Path.Value ?? string.Empty);
    };
});

app.UseCors(FrontendCorsPolicy);

app.UseExceptionHandler(exceptionHandlerApp =>
{
    exceptionHandlerApp.UseCors(FrontendCorsPolicy);
    exceptionHandlerApp.Run(async context =>
    {
        if (context.Response.HasStarted)
        {
            return;
        }

        var correlationId = CorrelationIdMiddleware.ResolveOrCreate(context);
        var correlationIdString = correlationId.ToString("D");
        var exceptionFeature = context.Features.Get<IExceptionHandlerFeature>();
        var logger = context.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger("DatingWeb.Api.ExceptionHandler");

        using (LogContext.PushProperty(CorrelationIdConstants.LogPropertyName, correlationIdString))
        {
            if (exceptionFeature?.Error is not null)
            {
                logger.LogError(
                    exceptionFeature.Error,
                    "Unhandled exception occurred for {RequestMethod} {RequestPath}.",
                    context.Request.Method,
                    context.Request.Path.Value ?? string.Empty);
            }
            else
            {
                logger.LogError(
                    "Unhandled exception occurred for {RequestMethod} {RequestPath}.",
                    context.Request.Method,
                    context.Request.Path.Value ?? string.Empty);
            }
        }

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/json";
        SecurityHeadersMiddleware.ApplySecurityHeaders(context.Response.Headers);
        CorrelationIdMiddleware.ApplyCorrelationIdHeader(context, correlationId);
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

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.Use(async (context, next) =>
{
    if (HttpMethods.IsPost(context.Request.Method)
        && (context.Request.Path.Value ?? string.Empty).TrimEnd('/').Equals("/api/files", StringComparison.OrdinalIgnoreCase))
    {
        var maxSizeFeature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (maxSizeFeature is { IsReadOnly: false })
        {
            var appSettingReader = context.RequestServices.GetService<IAppSettingReader>();
            var fileOptions = context.RequestServices.GetService<IOptions<FileStorageOptions>>()?.Value
                ?? startupFileStorageOptions;
            var defaultMaxPurposeBytes = new[]
            {
                fileOptions.MaxAvatarBytes,
                fileOptions.MaxMemoryImageBytes,
                fileOptions.MaxDatePlanCoverBytes,
                fileOptions.MaxCoupleHeroBackgroundBytes,
                fileOptions.MaxSupportAttachmentBytes
            }.Max();
            var fallbackMb = Math.Max(1, (int)Math.Ceiling(defaultMaxPurposeBytes / (1024d * 1024d)));
            var configuredMb = appSettingReader is not null
                ? await appSettingReader.GetIntAsync(
                    AppSettingKeys.FileMaxUploadSizeMb,
                    fallbackMb,
                    min: 1,
                    max: 50,
                    cancellationToken: context.RequestAborted)
                : fallbackMb;

            var effectiveUploadBytes = Math.Max(configuredMb * 1024L * 1024L, fileOptions.MaxAvatarBytes);
            maxSizeFeature.MaxRequestBodySize = effectiveUploadBytes + MultipartOverheadBytes;
        }
    }

    await next();
});

app.MapControllers();
app.MapHub<CoupleSyncHub>(CoupleSyncHub.HubRoute);

app.Run();

public partial class Program { }

