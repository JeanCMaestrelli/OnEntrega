using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OnEntrega.Api.Security;

namespace OnEntrega.IntegrationTests;

public sealed class TrustedProxyTests
{
    [Theory]
    [InlineData("172.28.0.2", "172.28.0.2", true)]
    [InlineData("172.28.0.2", "::ffff:172.28.0.2", true)]
    [InlineData("172.28.0.2", "172.28.0.3", false)]
    [InlineData(null, "127.0.0.1", false)]
    public async Task Only_explicit_proxies_can_supply_HTTPS_and_client_IP_and_never_replace_Host(string? known, string remote, bool forwarded)
    {
        await using var app = Create(known, remote);
        await app.StartAsync();
        using var client = app.GetTestClient(); client.BaseAddress = new("http://central.example");
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Add("X-Forwarded-For", "203.0.113.9");
        request.Headers.Add("X-Forwarded-Proto", "https");
        request.Headers.Add("X-Forwarded-Host", "attacker.example");
        using var response = await client.SendAsync(request);
        if (forwarded)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = (await response.Content.ReadFromJsonAsync<Observed>())!;
            Assert.Equal("https", result.Scheme); Assert.Equal("203.0.113.9", result.Ip);
            Assert.Equal("central.example", result.Host);
        }
        else
        {
            Assert.Equal(HttpStatusCode.TemporaryRedirect, response.StatusCode);
            Assert.Equal("https://central.example/", response.Headers.Location!.ToString());
        }
    }

    [Fact]
    public async Task Mismatched_forwarded_header_chains_are_not_trusted()
    {
        await using var app = Create("172.28.0.2", "172.28.0.2"); await app.StartAsync();
        using var client = app.GetTestClient(); client.BaseAddress = new("http://central.example");
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.9, 203.0.113.10");
        client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        Assert.Equal(HttpStatusCode.TemporaryRedirect, (await client.GetAsync("/")).StatusCode);
    }

    [Theory]
    [InlineData("*")]
    [InlineData("0.0.0.0")]
    [InlineData("::")]
    [InlineData("172.28.0.0/16")]
    public void Invalid_or_unrestricted_proxy_configuration_is_rejected(string value) => Assert.Throws<InvalidOperationException>(() => Create(value, "172.28.0.2"));

    private static WebApplication Create(string? known, string remote)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["AllowedHosts"] = "central.example" });
        if (known is not null) builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ReverseProxy:KnownProxies:0"] = known });
        builder.AddTrustedProxy();
        builder.Services.AddHttpsRedirection(options => options.HttpsPort = 443);
        var app = builder.Build();
        app.Use((context, next) => { context.Connection.RemoteIpAddress = IPAddress.Parse(remote); return next(context); });
        app.UseForwardedHeaders(); app.UseHttpsRedirection();
        app.MapGet("/", (HttpContext context) => new Observed(context.Request.Scheme, context.Connection.RemoteIpAddress?.ToString(), context.Request.Host.Value));
        return app;
    }
    private sealed record Observed(string Scheme, string? Ip, string? Host);
}
