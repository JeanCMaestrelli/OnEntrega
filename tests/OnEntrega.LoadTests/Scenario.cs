using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using OnEntrega.Contracts.V1;

namespace OnEntrega.LoadTests;

internal sealed class Scenario(Manifest manifest, string directory, bool smoke)
{
    private sealed record Fix(PhaseMetrics Metrics, long SentAt);
    private readonly ConcurrentDictionary<(Guid, long), Fix> fixes = new();
    private readonly List<object> results = [];
    private readonly Dictionary<Guid, LiveSocket> apps = new();
    private readonly List<LiveSocket> centrals = [];
    private PhaseMetrics? current;

    public async Task Run()
    {
        try
        {
            await Connect();
            await ProbeIsolation();
            await Phase("aquecimento", Math.Min(10, manifest.Companies.Length), smoke ? 6 : 20);
            if (!smoke) await Phase("rampa-25-empresas", 25, 20);
            await Phase("gps-100-empresas", manifest.Companies.Length, smoke ? 8 : 120);
            await Phase("gps-e-operacao", manifest.Companies.Length, smoke ? 12 : 60, mixed: true);
            await Disconnect();
            await Phase("contingencia-http-10s", manifest.Companies.Length, smoke ? 12 : 30, fallback: true);
            var reconnect = Stopwatch.StartNew();
            await Connect();
            await Files.Save(directory, "reconnect.json", new { sockets = apps.Count + centrals.Count, durationMs = reconnect.Elapsed.TotalMilliseconds });
            await Phase("signalr-recuperado", manifest.Companies.Length, smoke ? 8 : 30);
        }
        finally
        {
            await Disconnect();
            await Files.Save(directory, "results.json", results);
        }
    }
    private async Task Connect()
    {
        current = new PhaseMetrics("conexoes");
        var openedApps = new ConcurrentBag<(Guid, LiveSocket)>();
        var openedCentrals = new ConcurrentBag<LiveSocket>();
        try
        {
            await Parallel.ForEachAsync(manifest.Companies, new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (company, _) =>
            {
                var allowed = company.Drivers.Select(d => d.ShiftId).ToHashSet();
                openedCentrals.Add(await LiveSocket.Open($"/api/v1/tenants/{company.TenantId}/operation-map/live?unitId={company.UnitId}",
                    company.Token, true, frame => Event(company, allowed, frame), error => current?.Error("socketErrors", error)));
                foreach (var driver in company.Drivers)
                    openedApps.Add((driver.ShiftId, await LiveSocket.Open($"/api/v1/tenants/{company.TenantId}/shifts/{driver.ShiftId}/location-live",
                        driver.Token, false, null, error => current?.Error("socketErrors", error))));
            });
            foreach (var (id, socket) in openedApps) apps.Add(id, socket);
            centrals.AddRange(openedCentrals);
            Console.WriteLine($"CONECTADOS: {apps.Count} apps + {centrals.Count} centrais.");
        }
        catch
        {
            foreach (var (_, socket) in openedApps) await socket.DisposeAsync();
            foreach (var socket in openedCentrals) await socket.DisposeAsync();
            throw;
        }
    }
    private async Task Disconnect()
    {
        await Task.WhenAll(apps.Values.Concat(centrals).Select(async s => await s.DisposeAsync()));
        apps.Clear(); centrals.Clear();
    }
    private void Event(CompanySeed company, HashSet<Guid> shifts, JsonElement frame)
    {
        if (frame.GetProperty("target").GetString() == "ItineraryChanged")
        {
            var itinerary = frame.GetProperty("arguments")[0].Deserialize<MapItineraryChanged>(Files.Json)!;
            current?.Count(itinerary.TenantId == company.TenantId && itinerary.UnitId == company.UnitId
                && shifts.Contains(itinerary.ShiftId) ? "itineraryEvents" : "tenantLeaks");
            return;
        }
        if (frame.GetProperty("target").GetString() != "PositionUpdated")
        { current?.Count("unexpectedEvents"); return; }
        var update = frame.GetProperty("arguments")[0].Deserialize<MapPositionUpdate>(Files.Json)!;
        if (update.TenantId != company.TenantId || update.UnitId != company.UnitId || !shifts.Contains(update.ShiftId))
        { current?.Count("tenantLeaks"); return; }
        if (fixes.TryRemove((update.ShiftId, update.CapturedAt.UtcTicks), out var fix))
        {
            fix.Metrics.Count("mapEvents");
            fix.Metrics.Time("gpsToMap", Stopwatch.GetElapsedTime(fix.SentAt).TotalMilliseconds);
        }
        else current?.Count("unmatchedEvents");
    }
    private async Task ProbeIsolation()
    {
        var denied = 0;
        for (var i = 0; i < manifest.Companies.Length; i++)
        {
            var own = manifest.Companies[i];
            var foreign = manifest.Companies[(i + 1) % manifest.Companies.Length];
            using var central = Files.Client(own.Token);
            using var driver = Files.Client(own.Drivers[0].Token);
            using var a = await central.GetAsync($"/api/v1/tenants/{foreign.TenantId}/operation-map?unitId={foreign.UnitId}");
            using var b = await driver.GetAsync($"/api/v1/tenants/{foreign.TenantId}/shifts/{foreign.Drivers[0].ShiftId}/location-live");
            if (a.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
                || b.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.NotFound))
                throw new InvalidOperationException($"Isolamento entre empresas falhou: mapa={(int)a.StatusCode}, GPS={(int)b.StatusCode}.");
            denied += 2;
        }
        await Files.Save(directory, "isolation.json", new { denied, passed = true });
    }
    private async Task Phase(string name, int count, int seconds, bool fallback = false, bool mixed = false)
    {
        var metrics = new PhaseMetrics(name);
        current = metrics;
        var companies = manifest.Companies.Take(count).ToArray();
        var start = Stopwatch.GetTimestamp();
        var tasks = new List<Task>();
        var index = 0;
        foreach (var company in companies)
        {
            foreach (var driver in company.Drivers)
            {
                var offset = index++ * 2000.0 / (count * 3);
                tasks.Add(Positions(company, driver, metrics, start, offset, seconds, fallback));
            }
            if (fallback) tasks.Add(Poll(company, metrics, start, tasks.Count % 100 * 20, seconds));
            if (mixed) tasks.Add(Operations(company, metrics, start, (tasks.Count % 100) * 40, seconds));
        }
        Console.WriteLine($"FASE {name}: {count} empresas, {count * 3} entregadores, {seconds}s.");
        await Task.WhenAll(tasks);
        await Until(start, seconds * 1000);
        await Task.Delay(1200);
        var pending = fixes.Where(p => ReferenceEquals(p.Value.Metrics, metrics)).Select(p => p.Key).ToArray();
        metrics.Count("missingMapEvents", pending.Length);
        foreach (var key in pending) fixes.TryRemove(key, out _);
        var report = metrics.Finish(count, seconds, fallback);
        results.Add(report);
        await Files.Save(directory, "results.json", results);
        Console.WriteLine($"CONCLUÍDA: {name}");
    }
    private async Task Positions(CompanySeed company, DriverSeed driver, PhaseMetrics metrics, long start,
        double offset, int seconds, bool fallback)
    {
        using var http = fallback ? Files.Client(driver.Token) : null;
        var period = fallback ? 10000 : 2000;
        ReportPositionRequest? first = null;
        for (var due = offset; due < seconds * 1000; due += period)
        {
            await Until(start, due);
            var lag = Math.Max(0, Stopwatch.GetElapsedTime(start).TotalMilliseconds - due);
            metrics.Time("scheduleLag", lag);
            if (lag > period) metrics.Count("lateGpsSlots");
            var captured = DateTimeOffset.UtcNow;
            captured = new DateTimeOffset(captured.Ticks / 10 * 10, TimeSpan.Zero); // PostgreSQL microsecond precision.
            var fix = new ReportPositionRequest(-25.4 + Math.Sin(due / 10000) * .001, -49.2 + Math.Cos(due / 10000) * .001, 5, captured, true);
            first ??= fix;
            var sent = Stopwatch.GetTimestamp();
            if (!fallback) fixes[(driver.ShiftId, captured.UtcTicks)] = new(metrics, sent);
            metrics.Count("gpsSent");
            try
            {
                bool accepted;
                if (fallback)
                {
                    using var response = await http!.PutAsJsonAsync($"/api/v1/tenants/{company.TenantId}/shifts/{driver.ShiftId}/position", fix);
                    if (!response.IsSuccessStatusCode) throw new HttpRequestException("GPS HTTP " + (int)response.StatusCode);
                    accepted = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accepted").GetBoolean();
                }
                else accepted = await apps[driver.ShiftId].Report(fix);
                metrics.Time("gpsAck", Stopwatch.GetElapsedTime(sent).TotalMilliseconds);
                metrics.Count(accepted ? "gpsAccepted" : "gpsRejected");
            }
            catch (Exception error) { metrics.Error("gpsErrors", error); }
        }
        if (fallback && first is not null)
        {
            try
            {
                using var response = await http!.PutAsJsonAsync($"/api/v1/tenants/{company.TenantId}/shifts/{driver.ShiftId}/position", first);
                response.EnsureSuccessStatusCode();
                if ((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accepted").GetBoolean())
                    metrics.Count("positionRegressions");
                else metrics.Count("staleGpsRejected");
            }
            catch (Exception error) { metrics.Error("gpsErrors", error); }
        }
    }
    private static async Task Poll(CompanySeed company, PhaseMetrics metrics, long start, double offset, int seconds)
    {
        using var http = Files.Client(company.Token);
        var seen = new Dictionary<Guid, DateTimeOffset>();
        for (var due = offset; due < seconds * 1000; due += 10000)
        {
            await Until(start, due);
            try
            {
                var began = Stopwatch.GetTimestamp();
                var map = (await http.GetFromJsonAsync<OperationMapResponse>($"/api/v1/tenants/{company.TenantId}/operation-map?unitId={company.UnitId}"))!;
                metrics.Time("mapSnapshot", Stopwatch.GetElapsedTime(began).TotalMilliseconds);
                if (map.UnitId != company.UnitId || map.Drivers.Any(d => !company.Drivers.Any(s => s.ShiftId == d.ShiftId)))
                    metrics.Count("tenantLeaks");
                foreach (var driver in map.Drivers.Where(d => d.CapturedAt.HasValue))
                {
                    if (seen.TryGetValue(driver.ShiftId, out var previous) && driver.CapturedAt < previous) metrics.Count("positionRegressions");
                    seen[driver.ShiftId] = driver.CapturedAt!.Value;
                    metrics.Time("snapshotGpsAge", (DateTimeOffset.UtcNow - driver.CapturedAt.Value).TotalMilliseconds);
                }
                metrics.Count("mapSnapshots");
            }
            catch (Exception error) { metrics.Error("mapErrors", error); }
        }
    }
    private static async Task Operations(CompanySeed company, PhaseMetrics metrics, long start, double offset, int seconds)
    {
        using var central = Files.Client(company.Token);
        var apps = company.Drivers.Select(d => Files.Client(d.Token)).ToArray();
        var root = $"/api/v1/tenants/{company.TenantId}";
        var cycle = 0;
        try
        {
            for (var due = offset; due < seconds * 1000; due += 15000)
            {
                await Until(start, due);
                var began = Stopwatch.GetTimestamp();
                try
                {
                    var driver = company.Drivers[cycle % 3];
                    var app = apps[cycle++ % 3];
                    var order = await Request<OrderResponse>(central, HttpMethod.Post, root + "/orders", new CreateOrderRequest(Guid.NewGuid(),
                        new(company.UnitId, company.Customer.Id, company.Customer.Addresses[0].Id, "whatsapp", "on_delivery", "pix",
                            [new(company.Product.Id, "exchange", 1, 0, company.Product.Version)])), "createOrder", metrics);
                    var path = root + $"/orders/{order.Id}";
                    var options = await Request<AssignmentOptionResponse[]>(central, HttpMethod.Get, path + "/assignment-options", null, "assignmentOptions", metrics);
                    if (options.Length != 3 || options.Any(o => !company.Drivers.Any(d => d.ShiftId == o.ShiftId))) throw new InvalidOperationException("Opções de atribuição inválidas.");
                    order = await Request<OrderResponse>(central, HttpMethod.Post, path + "/assign", new AssignOrderRequest(Guid.NewGuid(), driver.ShiftId, order.Version), "assignOrder", metrics);
                    var trip = order.Dispatches!.Single();
                    var tripPath = path + $"/dispatches/{trip.Id}";
                    var started = await Request<DeliveryReceiptResponse>(app, HttpMethod.Post, tripPath + "/start",
                        new StartDeliveryRequest(Guid.NewGuid(), trip.Version, DateTimeOffset.UtcNow), "startDelivery", metrics);
                    var complete = new CompleteDeliveryRequest(Guid.NewGuid(), started.Version, DateTimeOffset.UtcNow,
                        [new(trip.Items[0].Id, 1, 1)], 120, "pix");
                    var receipt = await Request<DeliveryReceiptResponse>(app, HttpMethod.Post, tripPath + "/complete", complete, "completeDelivery", metrics);
                    // Replay exactly the same command, representing a lost response and subsequent retry.
                    var replay = await Request<DeliveryReceiptResponse>(app, HttpMethod.Post, tripPath + "/complete", complete, "replayDelivery", metrics);
                    if (receipt != replay) // Records contain optional arrays; compare scalar business outcome explicitly.
                        if (receipt.DispatchId != replay.DispatchId || receipt.Version != replay.Version || receipt.PaidAmount != replay.PaidAmount)
                            throw new InvalidOperationException("Reenvio alterou o resultado da entrega.");
                    order = await Request<OrderResponse>(central, HttpMethod.Get, path, null, "orderDetails", metrics);
                    if (order.Status != "delivered" || order.Dispatches!.Length != 1 || order.PaidAmount != 120 || order.DeliveredAmount != 120)
                        throw new InvalidOperationException("Entrega final inconsistente.");
                    await Request<OperationMapResponse>(central, HttpMethod.Get, root + "/operation-map", null, "mapSnapshot", metrics);
                    metrics.Time("orderCycle", Stopwatch.GetElapsedTime(began).TotalMilliseconds);
                    metrics.Count("completedOrderCycles");
                }
                catch (Exception error) { metrics.Error("operationErrors", error); }
            }
        }
        finally { foreach (var app in apps) app.Dispose(); }
    }
    private static async Task<T> Request<T>(HttpClient client, HttpMethod method, string path, object? body, string metric, PhaseMetrics metrics)
    {
        var start = Stopwatch.GetTimestamp();
        using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        using var response = await client.SendAsync(request);
        metrics.Time(metric, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        metrics.Count("httpRequests");
        if (!response.IsSuccessStatusCode) throw new HttpRequestException($"{metric}: HTTP {(int)response.StatusCode}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
    private static async Task Until(long start, double milliseconds)
    {
        var remaining = milliseconds - Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (remaining > 0) await Task.Delay(TimeSpan.FromMilliseconds(remaining));
    }
}
