using System.Diagnostics;
using OnEntrega.IntegrationTests;
using System.Net.Http.Json;
using OnEntrega.Contracts.V1;
using OnEntrega.Application.Maps;

namespace OnEntrega.BrowserHost;

internal static class EntryPoint
{
    public static async Task<int> Main(string[] args)
    {
        Directory.SetCurrentDirectory(AppContext.BaseDirectory);
        var fixture = new AccessFixture {
            BrowserHost = true,
            RoutePlanner = args.Contains("--mobile-flow", StringComparer.Ordinal)
                || Environment.GetEnvironmentVariable("ONENTREGA_TEST_ITINERARY_ROUTES") == "1" ? new TestRoutePlanner() : null
        };
        try
        {
            await fixture.InitializeAsync();
            if (args.Contains("--mobile-shifts", StringComparer.Ordinal))
            {
                // Explicit opt-in, only in this disposable test host. Never seeds the development database.
                foreach (var (client, company) in new[] { (fixture.OwnerA, fixture.CompanyA), (fixture.OwnerB, fixture.CompanyB) })
                {
                    var result = await client.PostAsJsonAsync($"/api/v1/tenants/{company.Id}/vehicles",
                        new CreateVehicleRequest("Moto do piloto de teste", "APP1A23", "motorcycle", company.InitialUnitId));
                    result.EnsureSuccessStatusCode();
                }
            }
            Console.WriteLine("Servidor de testes disponível em https://localhost:7243 (banco temporário).");
            if (args.Contains("--serve", StringComparer.Ordinal))
            {
                Console.WriteLine("Pressione Enter para encerrar e remover o banco de testes.");
                Console.ReadLine();
                return 0;
            }
            var web = Environment.GetEnvironmentVariable("ONENTREGA_WEB_PATH")
                ?? throw new InvalidOperationException("Configure ONENTREGA_WEB_PATH.");
            var start = new ProcessStartInfo("node") { WorkingDirectory = web, UseShellExecute = false };
            start.ArgumentList.Add(Path.Combine(web, "node_modules", "@playwright", "test", "cli.js"));
            start.ArgumentList.Add("test");
            if (Environment.GetEnvironmentVariable("ONENTREGA_E2E_GREP") is { Length: > 0 } grep)
            {
                start.ArgumentList.Add("--grep");
                start.ArgumentList.Add(grep);
            }
            start.Environment["E2E_BASE_URL"] = "https://localhost:7243";
            start.Environment["E2E_TENANT_A"] = fixture.CompanyA.Id.ToString();
            start.Environment["E2E_TENANT_B"] = fixture.CompanyB.Id.ToString();
            using var tests = Process.Start(start)!;
            await tests.WaitForExitAsync();
            return tests.ExitCode;
        }
        finally { await fixture.DisposeAsync(); }
    }

    // Explicit test-host opt-in: no coordinates or API keys leave the local fixture.
    private sealed class TestRoutePlanner : IRoutePlanner
    {
        public bool Available => true;
        public Task<PlannedRoute?> CalculateAsync(RouteLocation origin, RouteLocation destination, string mode, CancellationToken ct) =>
            Task.FromResult<PlannedRoute?>(new([
                [[origin.Longitude, origin.Latitude], [origin.Longitude, destination.Latitude], [destination.Longitude, destination.Latitude]]
            ], 1750, 245));
    }
}
