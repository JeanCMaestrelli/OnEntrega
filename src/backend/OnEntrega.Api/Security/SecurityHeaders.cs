namespace OnEntrega.Api.Security;

public static class SecurityHeaders
{
    private const string ContentPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self'; " +
        "style-src-attr 'unsafe-inline'; worker-src 'self'; img-src 'self' data: blob:; font-src 'self'; connect-src 'self' WEBSOCKET_ORIGIN https://viacep.com.br https://tiles.openfreemap.org; " +
        "object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers["X-Content-Type-Options"] = "nosniff";
            headers["X-Frame-Options"] = "DENY";
            headers["Content-Security-Policy"] = ContentPolicy.Replace("WEBSOCKET_ORIGIN", "wss://" + context.Request.Host.ToUriComponent());
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(self)";
            if (context.Request.Path.StartsWithSegments("/api")) headers.CacheControl = "no-store";
            return Task.CompletedTask;
        });

        await next(context);
    });
}
