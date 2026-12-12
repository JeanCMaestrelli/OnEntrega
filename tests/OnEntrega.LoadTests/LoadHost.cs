using System.Diagnostics;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using OnEntrega.Contracts.V1;
using OnEntrega.Infrastructure.Persistence;
using OnEntrega.IntegrationTests;

namespace OnEntrega.LoadTests;

internal static class LoadHost
{
    public static async Task Run(string directory, int companies)
    {
        var metrics = new DatabaseMetrics();
        var fixture = new AccessFixture { BrowserHost = true, BrowserPort = 7245, PoolSize = 60,
            ConfigureTestServices = services => services.AddDbContext<AppDbContext>(o => o.AddInterceptors(metrics)) };
        using var stop = new CancellationTokenSource();
        Task? sampler = null;
        try
        {
            await fixture.InitializeAsync();
            var rows = new CompanySeed[companies];
            await Parallel.ForEachAsync(Enumerable.Range(0, companies), new ParallelOptions { MaxDegreeOfParallelism = 4 },
                async (i, _) => rows[i] = await Seed(fixture, i));
            var database = new NpgsqlConnectionStringBuilder(fixture.RuntimeConnection).Database!;
            await Files.Save(directory, "manifest.private.json", new Manifest(Environment.ProcessId, database, rows));
            // The private manifest is temporary and removed by the parent after cleanup.
            sampler = Sample(directory, fixture.RuntimeConnection, metrics, stop.Token);
            Console.WriteLine($"READY: {companies} empresas, {companies * 3} entregadores, porta 7245.");
            await Console.In.ReadLineAsync();
            stop.Cancel();
            try { await sampler; } catch (OperationCanceledException) { }
            await Verify(directory, fixture.RuntimeConnection, rows);
        }
        finally
        {
            stop.Cancel();
            if (sampler is not null) try { await sampler; } catch (OperationCanceledException) { }
            await fixture.DisposeAsync();
            Console.WriteLine("CLEANUP: banco e papel temporários removidos.");
        }
    }

    private static async Task<CompanySeed> Seed(AccessFixture fixture, int index)
    {
        var owner = await fixture.NewUserAsync();
        using var central = owner.Client;
        var company = await Read<TenantResponse>(await fixture.Platform.PostAsJsonAsync("/api/v1/platform/tenants",
            new CreateTenantRequest($"EMPRESA FICTÍCIA {index + 1}", owner.Id, "BASE DO TESTE", "ENDEREÇO FICTÍCIO, 100",
                LegalName: $"EMPRESA FICTÍCIA {index + 1} LTDA")));
        var root = $"/api/v1/tenants/{company.Id}";
        var role = (await central.GetFromJsonAsync<RoleResponse[]>(root + "/roles"))!.Single(r => r.Name == "Entregador");
        var product = await Read<ProductResponse>(await central.PostAsJsonAsync(root + "/products",
            new CreateProductRequest("CARGA", "PRODUTO FICTÍCIO", 120, 300, 180)));
        var address = new AddressDetails("01001000", "RUA FICTÍCIA DO TESTE", "100", "CENTRO", "CURITIBA", "PR");
        var customer = await Read<CustomerResponse>(await central.PostAsJsonAsync(root + "/customers",
            new CreateCustomerRequest("CLIENTE FICTÍCIO", "41999990000", [new(null, "PRINCIPAL", address, true,
                Location: new(-25.4 + index * 0.0001, -49.2, "manual", address))], true, AllowContainerReturnLater: true)));
        (await central.PostAsJsonAsync(root + "/inventory/movements", new CreateStockMovementRequest(Guid.NewGuid(),
            company.InitialUnitId, product.Id, "entry", 3000, 0, "ESTOQUE DO TESTE", 0))).EnsureSuccessStatusCode();
        var drivers = new DriverSeed[3];
        for (var n = 0; n < 3; n++)
        {
            var person = await fixture.NewUserAsync();
            using var app = person.Client;
            (await central.PostAsJsonAsync(root + "/members", new AddMemberRequest(person.Id, role.Id, false, [company.InitialUnitId]))).EnsureSuccessStatusCode();
            var vehicle = await Read<VehicleResponse>(await central.PostAsJsonAsync(root + "/vehicles",
                new CreateVehicleRequest($"VEÍCULO {n + 1}", $"TES{n + 1}A23", n == 2 ? "pickup" : "motorcycle", company.InitialUnitId)));
            var shift = await Read<ShiftResponse>(await app.PostAsJsonAsync(root + "/shifts",
                new OpenShiftRequest(Guid.NewGuid(), company.InitialUnitId, vehicle.Id)));
            (await central.PostAsJsonAsync(root + $"/shifts/{shift.Id}/cargo", new TransferCargoRequest(Guid.NewGuid(), product.Id,
                "load", 500, 0, "CARGA DO TESTE", 0, n + 1))).EnsureSuccessStatusCode();
            drivers[n] = new(shift.Id, app.DefaultRequestHeaders.Authorization!.Parameter!);
        }
        // Keep both assigned and waiting orders present in every map snapshot.
        for (var n = 0; n < 6; n++)
        {
            var order = await Read<OrderResponse>(await central.PostAsJsonAsync(root + "/orders", new CreateOrderRequest(Guid.NewGuid(),
                new(company.InitialUnitId, customer.Id, customer.Addresses[0].Id, "phone", "on_delivery", "pix", [new(product.Id, "exchange", 1, 0, product.Version)]))));
            if (n < 3) (await central.PostAsJsonAsync(root + $"/orders/{order.Id}/assign",
                new AssignOrderRequest(Guid.NewGuid(), drivers[n].ShiftId, order.Version))).EnsureSuccessStatusCode();
        }
        if ((index + 1) % 10 == 0) Console.WriteLine($"SEED: empresa {index + 1} preparada.");
        return new(company.Id, company.InitialUnitId, central.DefaultRequestHeaders.Authorization!.Parameter!, product, customer, drivers);
    }
    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        using (response)
        {
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"Seed HTTP {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            return (await response.Content.ReadFromJsonAsync<T>())!;
        }
    }

    private static async Task Sample(string directory, string runtime, DatabaseMetrics metrics, CancellationToken ct)
    {
        await using var writer = new StreamWriter(Path.Combine(directory, "server-samples.jsonl"));
        await using var connection = new NpgsqlConnection(runtime);
        await connection.OpenAsync(ct);
        using var process = Process.GetCurrentProcess();
        while (!ct.IsCancellationRequested)
        {
            process.Refresh();
            var pg = new Dictionary<string, object?>();
            await using (var command = new NpgsqlCommand("""
                SELECT xact_commit,xact_rollback,blks_read,blks_hit,tup_inserted,tup_updated,deadlocks,temp_bytes,
                (SELECT count(*) FROM pg_stat_activity WHERE datname=current_database()) connections,
                (SELECT count(*) FROM pg_stat_activity WHERE datname=current_database() AND wait_event_type='Lock') waiting_locks
                FROM pg_stat_database WHERE datname=current_database()
                """, connection))
            await using (var reader = await command.ExecuteReaderAsync(ct))
            {
                await reader.ReadAsync(ct);
                for (var i = 0; i < reader.FieldCount; i++) pg[reader.GetName(i)] = reader.GetValue(i);
            }
            var gc = GC.GetGCMemoryInfo();
            await writer.WriteLineAsync(System.Text.Json.JsonSerializer.Serialize(new { at = DateTimeOffset.UtcNow,
                cpuMilliseconds = process.TotalProcessorTime.TotalMilliseconds, workingSetBytes = process.WorkingSet64,
                privateBytes = process.PrivateMemorySize64, managedHeapBytes = gc.HeapSizeBytes,
                gen2Collections = GC.CollectionCount(2), threadPoolThreads = ThreadPool.ThreadCount,
                threadPoolQueue = ThreadPool.PendingWorkItemCount, db = metrics.Snapshot(), postgres = pg }));
            await writer.FlushAsync(ct);
            await Task.Delay(2000, ct);
        }
    }

    private static async Task Verify(string directory, string runtime, CompanySeed[] companies)
    {
        // Aggregate verification through the normal limited role, selecting each tenant with RLS.
        var findings = new List<object>();
        foreach (var company in companies)
        {
            using var central = Files.Client(company.Token);
            var root = $"/api/v1/tenants/{company.TenantId}";
            var map = (await central.GetFromJsonAsync<OperationMapResponse>(root + "/operation-map"))!;
            var expected = company.Drivers.Select(d => d.ShiftId).ToHashSet();
            if (map.Drivers.Length != 3 || map.Drivers.Any(d => !expected.Contains(d.ShiftId) || d.Position is null))
                throw new InvalidOperationException("Snapshot final de GPS inválido.");
            var cargo = new List<object>();
            foreach (var driver in company.Drivers)
            {
                var balances = (await central.GetFromJsonAsync<CargoResponse>(root + $"/shifts/{driver.ShiftId}/cargo"))!.Balances;
                if (balances.Any(b => b.FullQuantity < 0 || b.EmptyQuantity < 0 || b.ReservedFull > b.FullQuantity
                    || b.FullQuantity + b.EmptyQuantity != 500))
                    throw new InvalidOperationException("Integridade da carga inválida.");
                cargo.Add(new { driver.ShiftId, balances });
            }
            findings.Add(new { company.TenantId, drivers = map.Drivers.Length, cargo });
        }
        await using var connection = new NpgsqlConnection(runtime);
        await connection.OpenAsync();
        await using var check = new NpgsqlCommand("SELECT count(*) FROM pg_class WHERE relrowsecurity AND relforcerowsecurity AND relnamespace='public'::regnamespace", connection);
        var rls = (long)(await check.ExecuteScalarAsync())!;
        await Files.Save(directory, "integrity.json", new { companies = findings.Count, drivers = companies.Length * 3, forcedRlsTables = rls,
            snapshotsAndCargoValid = true, findings });
    }
}
