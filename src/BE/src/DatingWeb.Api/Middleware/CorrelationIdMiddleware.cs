using DatingWeb.Application.Common;
using Serilog.Context;

namespace DatingWeb.Api.Middleware;

public sealed class CorrelationIdMiddleware
{
    private readonly RequestDelegate _next;

    public CorrelationIdMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = ResolveOrCreate(context);
        var correlationIdString = correlationId.ToString("D");

        context.Response.OnStarting(static state =>
        {
            var (httpContext, headerValue) = ((HttpContext, string))state;
            httpContext.Response.Headers[CorrelationIdConstants.HeaderName] = headerValue;
            return Task.CompletedTask;
        }, (context, correlationIdString));

        ApplyCorrelationIdHeader(context, correlationId);

        using (LogContext.PushProperty(CorrelationIdConstants.LogPropertyName, correlationIdString))
        {
            await _next(context);
        }

        if (!context.Response.HasStarted)
        {
            ApplyCorrelationIdHeader(context, correlationId);
        }
    }

    public static Guid ResolveOrCreate(HttpContext context)
    {
        if (context.Items.TryGetValue(CorrelationIdConstants.HttpContextItemKey, out var existing)
            && existing is Guid existingGuid
            && existingGuid != Guid.Empty)
        {
            return existingGuid;
        }

        Guid correlationId;
        if (context.Request.Headers.TryGetValue(CorrelationIdConstants.HeaderName, out var headerValues)
            && headerValues.Count == 1
            && CorrelationIdConstants.TryParseValid(headerValues[0], out var parsedGuid))
        {
            correlationId = parsedGuid;
        }
        else
        {
            correlationId = Guid.NewGuid();
        }

        context.Items[CorrelationIdConstants.HttpContextItemKey] = correlationId;
        return correlationId;
    }

    public static void ApplyCorrelationIdHeader(HttpContext context, Guid correlationId)
    {
        context.Response.Headers[CorrelationIdConstants.HeaderName] = correlationId.ToString("D");
    }
}

public static class CorrelationIdMiddlewareExtensions
{
    public static IApplicationBuilder UseDatingWebCorrelationId(this IApplicationBuilder app)
    {
        return app.UseMiddleware<CorrelationIdMiddleware>();
    }
}
