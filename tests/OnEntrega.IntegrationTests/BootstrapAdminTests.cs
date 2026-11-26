using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OnEntrega.Api.Authentication;
using OnEntrega.Contracts.V1;
using OnEntrega.Infrastructure.Authentication;

namespace OnEntrega.IntegrationTests;

public sealed class BootstrapAdminTests(AccessFixture fixture) : IClassFixture<AccessFixture>
{
    private const string InitialPassword = "Initial-Strong-Password-2026!";
    private static string NewEmail() => Guid.NewGuid().ToString("N") + "@test.invalid";
    private static IConfiguration Config(string? email = null, string? password = null) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Bootstrap:Email"] = email, ["Bootstrap:Password"] = password
        }).Build();

    [Fact]
    public async Task Startup_creates_configured_platform_admin_who_can_access_the_company_directory()
    {
        var email = NewEmail();
        await using var application = fixture.Factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Bootstrap:Email"] = email, ["Bootstrap:Password"] = InitialPassword })));
        using var client = application.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var csrf = (await client.GetFromJsonAsync<AccessFixture.Csrf>("/api/v1/auth/csrf"))!;
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf.Token);
        var login = await client.PostAsJsonAsync("/api/v1/auth/login?useCookies=true", new { email, password = InitialPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var me = (await client.GetFromJsonAsync<MeResponse>("/api/v1/me"))!;
        Assert.True(me.IsPlatformAdmin);
        Assert.Empty(me.Tenants);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/platform/tenants")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/tenants/{fixture.CompanyA.Id}/units")).StatusCode);
    }

    [Fact]
    public async Task Repeated_and_concurrent_bootstrap_preserves_identity_password_and_security_stamp()
    {
        var email = NewEmail();
        var config = Config(email, InitialPassword);
        await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => BootstrapAdmin.EnsureConfiguredAsync(fixture.Factory.Services, config)));
        using var scope = fixture.Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var first = (await users.FindByEmailAsync(email))!;
        var originalHash = first.PasswordHash;
        var originalStamp = first.SecurityStamp;
        await BootstrapAdmin.RunAsync(fixture.Factory.Services, Config(email, "Another-Strong-Password-2026!"));
        await BootstrapAdmin.EnsureConfiguredAsync(fixture.Factory.Services, Config(email));
        using var verifyScope = fixture.Factory.Services.CreateScope();
        var verifyUsers = verifyScope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var after = (await verifyUsers.FindByEmailAsync(email))!;
        Assert.Equal(first.Id, after.Id);
        Assert.Equal(originalHash, after.PasswordHash);
        Assert.Equal(originalStamp, after.SecurityStamp);
        Assert.True(after.IsPlatformAdmin);
        Assert.True(await verifyUsers.CheckPasswordAsync(after, InitialPassword));
        Assert.False(await verifyUsers.CheckPasswordAsync(after, "Another-Strong-Password-2026!"));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Bootstrap_does_not_promote_existing_users_or_reactivate_an_admin(bool isAdmin, bool isActive)
    {
        var email = NewEmail();
        using var scope = fixture.Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser { Id = Guid.NewGuid(), Email = email, UserName = email, IsPlatformAdmin = isAdmin, IsActive = isActive };
        Assert.True((await users.CreateAsync(user, InitialPassword)).Succeeded);
        var hash = user.PasswordHash;
        await Assert.ThrowsAsync<InvalidOperationException>(() => BootstrapAdmin.EnsureConfiguredAsync(fixture.Factory.Services, Config(email, InitialPassword)));
        using var verifyScope = fixture.Factory.Services.CreateScope();
        var after = (await verifyScope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().FindByEmailAsync(email))!;
        Assert.Equal(isAdmin, after.IsPlatformAdmin);
        Assert.Equal(isActive, after.IsActive);
        Assert.Equal(hash, after.PasswordHash);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("weak")]
    public async Task New_admin_requires_a_valid_initial_password(string? password)
    {
        var email = NewEmail();
        await Assert.ThrowsAsync<InvalidOperationException>(() => BootstrapAdmin.EnsureConfiguredAsync(fixture.Factory.Services, Config(email, password)));
        using var scope = fixture.Factory.Services.CreateScope();
        Assert.Null(await scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().FindByEmailAsync(email));
    }

    [Fact]
    public async Task Missing_configuration_does_not_create_a_default_access()
    {
        await BootstrapAdmin.EnsureConfiguredAsync(fixture.Factory.Services, Config());
        await Assert.ThrowsAsync<InvalidOperationException>(() => BootstrapAdmin.RunAsync(fixture.Factory.Services, Config()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => BootstrapAdmin.EnsureConfiguredAsync(fixture.Factory.Services, Config("invalid", InitialPassword)));
    }
}
