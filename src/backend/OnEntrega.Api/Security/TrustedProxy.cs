using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace OnEntrega.Api.Security;

public static class TrustedProxy
{
    public static void AddTrustedProxy(this WebApplicationBuilder builder)
    {
        var proxies = (builder.Configuration.GetSection("ReverseProxy:KnownProxies").Get<string[]>() ?? [])
            .Select(value => IPAddress.TryParse(value, out var address) && !address.Equals(IPAddress.Any) && !address.Equals(IPAddress.IPv6Any)
                ? address : throw new InvalidOperationException("ReverseProxy:KnownProxies deve conter somente os endereços IP dos proxies confiáveis."))
            .ToArray();
        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            // Empty allowlists must never enable forwarding: ASP.NET treats two empty lists as trust-all.
            options.ForwardedHeaders = proxies.Length == 0 ? ForwardedHeaders.None
                : ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 1;
            options.RequireHeaderSymmetry = true;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
            foreach (var proxy in proxies) options.KnownProxies.Add(proxy);
            // Caddy preserves Host. X-Forwarded-Host must not replace the host validated by AllowedHosts.
        });
    }
}
