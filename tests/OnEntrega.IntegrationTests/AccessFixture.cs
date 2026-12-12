using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Infrastructure.Authentication;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.IntegrationTests;

public sealed class AccessFixture : IAsyncLifetime
{
    private static int phoneSequence = 100;
    private static int clientSequence = 1;
    public bool BrowserHost { get; init; }
    public int BrowserPort { get; init; } = 7243;
    public Action<IServiceCollection>? ConfigureTestServices { get; init; }
    public OnEntrega.Application.Maps.IRoutePlanner? RoutePlanner { get; init; }
    public int PoolSize { get; init; } = 1;
    private const string Password = "Test-Only-Strong-Password-2026!";
    private readonly string database = "onentrega_test_" + Guid.NewGuid().ToString("N");
    private readonly string role = "test_app_" + Guid.NewGuid().ToString("N");
    private string adminConnection = "";
    public string RuntimeConnection { get; private set; } = "";
    public WebApplicationFactory<Program> Factory { get; private set; } = null!;
    public HttpClient Platform { get; private set; } = null!;
    public HttpClient OwnerA { get; private set; } = null!;
    public HttpClient OwnerB { get; private set; } = null!;
    public Guid UserA { get; private set; }
    public Guid UserB { get; private set; }
    public TenantResponse CompanyA { get; private set; } = null!;
    public TenantResponse CompanyB { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        adminConnection = Environment.GetEnvironmentVariable("ONENTREGA_TEST_ADMIN_CS")
            ?? throw new InvalidOperationException("Execute scripts/test-backend.ps1 com PostgreSQL disponível.");
        string databaseAdmin;
        await using (var connection = new NpgsqlConnection(adminConnection))
        {
            await connection.OpenAsync();
            await new NpgsqlCommand($"CREATE DATABASE {database}", connection).ExecuteNonQueryAsync();
            var password = Guid.NewGuid().ToString("N");
            await new NpgsqlCommand($"CREATE ROLE {role} LOGIN PASSWORD '{password}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS", connection).ExecuteNonQueryAsync();
            databaseAdmin = new NpgsqlConnectionStringBuilder(adminConnection) { Database = database }.ConnectionString;
            RuntimeConnection = new NpgsqlConnectionStringBuilder(adminConnection)
                { Database = database, Username = role, Password = password, MaxPoolSize = PoolSize }.ConnectionString;
        }
        await using (var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                         .UseNpgsql(databaseAdmin).Options, new TenantContext()))
            await db.Database.MigrateAsync();
        await using (var connection = new NpgsqlConnection(databaseAdmin))
        {
            await connection.OpenAsync();
            await new NpgsqlCommand($"GRANT USAGE ON SCHEMA public TO {role}; GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO {role}; GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO {role}", connection).ExecuteNonQueryAsync();
            // Match the runtime role in production, including tables recreated by rollback/reapply tests.
            await new NpgsqlCommand($"ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO {role}; ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT USAGE, SELECT ON SEQUENCES TO {role}", connection).ExecuteNonQueryAsync();
        }
        Factory = new AccessFactory(RuntimeConnection, RoutePlanner, ConfigureTestServices);
        if (BrowserHost)
        {
            var certificate = Environment.GetEnvironmentVariable("ONENTREGA_TEST_CERTIFICATE")!;
            var secret = Environment.GetEnvironmentVariable("ONENTREGA_TEST_CERTIFICATE_PASSWORD")!;
            Factory.UseKestrel(options => options.ListenLocalhost(BrowserPort, listen => listen.UseHttps(certificate, secret)));
        }
        using (var scope = Factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            await CreateIdentity(users, "platform@test.invalid", true);
            UserA = await CreateIdentity(users, "owner-a@test.invalid");
            UserB = await CreateIdentity(users, "owner-b@test.invalid");
        }
        Platform = await LoginAsync("platform@test.invalid");
        OwnerA = await LoginAsync("owner-a@test.invalid");
        OwnerB = await LoginAsync("owner-b@test.invalid");
        CompanyA = await CreateCompany("Distribuidora A", UserA);
        CompanyB = await CreateCompany("Distribuidora B", UserB);
    }

    public HttpClient Anonymous() => BrowserHost
        ? new HttpClient(new HttpClientHandler
          {
              AllowAutoRedirect = false,
              ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
          }) { BaseAddress = new Uri($"https://localhost:{BrowserPort}") }
        : Factory.CreateClient(new WebApplicationFactoryClientOptions
          { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    public async Task<HttpClient> LoginAsync(string email, bool cookies = false)
    {
        using var scope = Factory.Services.CreateScope();
        var identity = await scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().FindByEmailAsync(email);
        var company = identity is { IsPlatformAdmin: false, PhoneNumber: not null };
        var endpoint = company ? "company-login" : "login";
        object credentials = company ? new { phoneNumber = identity!.PhoneNumber, password = Password } : new { email, password = Password };
        var client = Anonymous();
        client.DefaultRequestHeaders.Add("X-Test-Client-IP", $"10.20.{Interlocked.Increment(ref clientSequence) / 250}.{clientSequence % 250 + 1}");
        var csrf = await client.GetFromJsonAsync<Csrf>("/api/v1/auth/csrf");
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf!.Token);
        var response = await client.PostAsJsonAsync($"/api/v1/auth/{endpoint}?useCookies={cookies.ToString().ToLowerInvariant()}", credentials);
        response.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        if (!cookies)
        {
            var token = await response.Content.ReadFromJsonAsync<Token>();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token!.AccessToken);
        }
        return client;
    }

    public async Task<(Guid Id, HttpClient Client)> NewUserAsync()
    {
        var email = Guid.NewGuid().ToString("N") + "@test.invalid";
        using var scope = Factory.Services.CreateScope();
        var id = await CreateIdentity(scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>(), email);
        return (id, await LoginAsync(email));
    }

    private async Task<TenantResponse> CreateCompany(string name, Guid owner)
    {
        var response = await Platform.PostAsJsonAsync("/api/v1/platform/tenants",
            new CreateTenantRequest(name, owner, "Base principal", "Rua de teste, 100", LegalName: name + " Ltda."));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TenantResponse>())!;
    }

    private static async Task<Guid> CreateIdentity(UserManager<AppUser> users, string email, bool platform = false)
    {
        var phone = email switch { "owner-a@test.invalid" => "41900000001", "owner-b@test.invalid" => "41900000002", _ => "419" + Interlocked.Increment(ref phoneSequence).ToString("D8") };
        var user = new AppUser { Id = Guid.NewGuid(), Email = email, UserName = platform ? email : phone,
            Name = platform ? null : email == "owner-a@test.invalid" ? "Responsável A" : email == "owner-b@test.invalid" ? "Responsável B" : "Pessoa " + Guid.NewGuid().ToString("N"),
            PhoneNumber = platform ? null : phone, IsPlatformAdmin = platform };
        var result = await users.CreateAsync(user, Password);
        Assert.True(result.Succeeded, string.Join(";", result.Errors.Select(e => e.Description)));
        return user.Id;
    }

    public AppDbContext OpenRuntimeContext(TenantContext context) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(RuntimeConnection).Options, context);

    public async Task DisposeAsync()
    {
        Platform?.Dispose(); OwnerA?.Dispose(); OwnerB?.Dispose();
        if (Factory is not null) await Factory.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        if (adminConnection.Length == 0) return;
        await using var connection = new NpgsqlConnection(adminConnection);
        await connection.OpenAsync();
        // Only the generated test database and role are removed.
        await new NpgsqlCommand($"DROP DATABASE IF EXISTS {database} WITH (FORCE)", connection).ExecuteNonQueryAsync();
        await new NpgsqlCommand($"DROP ROLE IF EXISTS {role}", connection).ExecuteNonQueryAsync();
    }

    public sealed record Csrf(string Token);
    private sealed record Token(string AccessToken);
    private sealed class AccessFactory(string connection, OnEntrega.Application.Maps.IRoutePlanner? routePlanner,
        Action<IServiceCollection>? configure) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) => builder
            .UseEnvironment("Testing").UseSetting("ConnectionStrings:Database", connection)
            .ConfigureServices(services => {
                services.AddSingleton<IStartupFilter, TestClientAddress>();
                if (routePlanner is not null) services.AddSingleton(routePlanner);
                configure?.Invoke(services);
            });
    }
    // Only the test host accepts this header; production never trusts client-supplied IPs.
    private sealed class TestClientAddress : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, continuation) =>
            {
                if (IPAddress.TryParse(context.Request.Headers["X-Test-Client-IP"], out var address))
                    context.Connection.RemoteIpAddress = address;
                await continuation();
            });
            next(app);
        };
    }

}
