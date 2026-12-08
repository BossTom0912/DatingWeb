namespace DatingWeb.Api.Middleware;

public sealed class SecurityHeadersMiddleware
{
    private readonly RequestDelegate _next;

    public SecurityHeadersMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(static state =>
        {
            var httpContext = (HttpContext)state;
            ApplySecurityHeaders(httpContext.Response.Headers);
            return Task.CompletedTask;
        }, context);

        ApplySecurityHeaders(context.Response.Headers);

        await _next(context);

        if (!context.Response.HasStarted)
        {
            ApplySecurityHeaders(context.Response.Headers);
        }
    }

    public static void ApplySecurityHeaders(IHeaderDictionary headers)
    {
        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        headers["Permissions-Policy"] = "geolocation=(), microphone=(), camera=()";
        headers.Remove("Server");
    }
}
