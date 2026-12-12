using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Npgsql;

namespace OnEntrega.LoadTests;

internal static class EntryPoint
{
    public static async Task<int> Main(string[] args)
    {
        var directory = Path.GetFullPath(args[1]);
        Directory.CreateDirectory(directory);
        if (args[0] == "--host")
        {
            Directory.SetCurrentDirectory(AppContext.BaseDirectory);
            await LoadHost.Run(directory, int.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture));
            return 0;
        }
        if (args[0] != "--run") throw new ArgumentException("Use --run <diretório> [--smoke].");
        var smoke = args.Contains("--smoke", StringComparer.Ordinal);
        var privatePath = Path.Combine(directory, "manifest.private.json");
        if (File.Exists(privatePath)) throw new InvalidOperationException("Use um diretório novo para cada execução.");
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        if (string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), "dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        start.ArgumentList.Add("--host"); start.ArgumentList.Add(directory); start.ArgumentList.Add(smoke ? "2" : "100");
        // Never inherit provider keys into a load test. No provider endpoints are exercised.
        start.Environment.Remove("Maps__Geoapify__ApiKey");
        using var host = Process.Start(start)!;
        var output = host.StandardOutput.ReadToEndAsync();
        var errors = host.StandardError.ReadToEndAsync();
        Manifest? manifest = null;
        try
        {
            var deadline = Stopwatch.StartNew();
            while (!File.Exists(privatePath))
            {
                if (host.HasExited) throw new InvalidOperationException("Host de carga encerrou durante a preparação.");
                if (deadline.Elapsed > TimeSpan.FromMinutes(15)) throw new TimeoutException("Preparação excedeu 15 minutos.");
                await Task.Delay(1000);
            }
            manifest = JsonSerializer.Deserialize<Manifest>(await File.ReadAllTextAsync(privatePath), Files.Json)!;
            Console.WriteLine($"PREPARADO: {manifest.Companies.Length} empresas fictícias; API PID {manifest.HostPid}.");
            await new Scenario(manifest, directory, smoke).Run();
        }
        finally
        {
            if (!host.HasExited) host.StandardInput.WriteLine();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            await host.WaitForExitAsync(timeout.Token);
            await File.WriteAllTextAsync(Path.Combine(directory, "host.log"), await output);
            await File.WriteAllTextAsync(Path.Combine(directory, "host-error.log"), await errors);
            File.Delete(privatePath);
        }
        if (host.ExitCode != 0) throw new InvalidOperationException("Host terminou com erro; consulte host-error.log.");
        await using (var connection = new NpgsqlConnection(Environment.GetEnvironmentVariable("ONENTREGA_TEST_ADMIN_CS")))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM pg_database WHERE datname=@database)", connection);
            command.Parameters.AddWithValue("database", manifest.Database);
            if ((bool)(await command.ExecuteScalarAsync())!) throw new InvalidOperationException("Banco temporário ainda existe.");
        }
        var results = JsonSerializer.Deserialize<JsonElement>(await File.ReadAllTextAsync(Path.Combine(directory, "results.json")));
        var failed = false;
        var latencyPassed = true;
        foreach (var phase in results.EnumerateArray())
        {
            var counters = phase.GetProperty("counters");
            long C(string key) => counters.TryGetProperty(key, out var value) ? value.GetInt64() : 0;
            var isFallback = phase.GetProperty("name").GetString() == "contingencia-http-10s";
            var correct = C("gpsSent") == C("gpsAccepted") && (isFallback || C("gpsSent") == C("mapEvents"))
                && new[] { "gpsErrors", "gpsRejected", "mapErrors", "operationErrors", "tenantLeaks", "unexpectedEvents",
                    "socketErrors", "unmatchedEvents", "missingMapEvents", "positionRegressions", "lateGpsSlots" }.All(k => C(k) == 0);
            failed |= !correct;
            foreach (var metric in phase.GetProperty("timings").EnumerateObject())
                if (metric.Name is "gpsAck" or "gpsToMap" or "mapSnapshot" or "orderCycle")
                    latencyPassed &= metric.Value.GetProperty("p95Ms").GetDouble() <= (metric.Name == "orderCycle" ? 3000 : 1000);
            Console.WriteLine($"{phase.GetProperty("name").GetString()}: GPS {C("gpsAccepted")}/{C("gpsSent")}, mapa {C("mapEvents")}, ciclos {C("completedOrderCycles")}, correto={correct}.");
        }
        await Files.Save(directory, "outcome.json", new { passed = !failed, latencyWithinTargets = latencyPassed,
            p95TargetMilliseconds = 1000, orderCycleP95TargetMilliseconds = 3000, cleanupConfirmed = true, smoke,
            serverBuild = "Release", postgresPoolMax = 60, physicalDevicesTested = false,
            renderingTested = false, externalProviderCalls = 0 });
        return failed ? 1 : 0;
    }
}
