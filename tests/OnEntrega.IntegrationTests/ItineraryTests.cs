using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OnEntrega.Api.Realtime;
using OnEntrega.Application.Access;
using OnEntrega.Application.Maps;
using OnEntrega.Contracts.V1;
using OnEntrega.Domain.Operations;
using OnEntrega.Infrastructure.Persistence;
using Npgsql;

namespace OnEntrega.IntegrationTests;

public sealed class ItineraryTests : IAsyncLifetime
{
    private readonly Planner planner = new();
    private AccessFixture fixture = null!;
    private Guid driverUserId;
    private string Root => $"/api/v1/tenants/{fixture.CompanyA.Id}";
    public async Task InitializeAsync() { fixture = new() { RoutePlanner = planner }; await fixture.InitializeAsync(); }
    public Task DisposeAsync() => fixture.DisposeAsync();
    private static async Task<T> Read<T>(HttpResponseMessage response)
    { using (response) { response.EnsureSuccessStatusCode(); return (await response.Content.ReadFromJsonAsync<T>())!; } }
    private async Task<(HttpClient Driver, ShiftResponse Shift, ProductResponse Product, CustomerResponse Customer, OrderResponse[] Orders)> Setup(int count = 3)
    {
        var person = await fixture.NewUserAsync(); var driver = person.Client;
        driverUserId = person.Id;
        var role = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!.Single(r => r.Name == "Entregador");
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(person.Id, role.Id, false, [fixture.CompanyA.InitialUnitId]))).EnsureSuccessStatusCode();
        var vehicle = await Read<VehicleResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/vehicles", new CreateVehicleRequest("MOTO ITINERÁRIO", "ITI1A23", "motorcycle", fixture.CompanyA.InitialUnitId)));
        var shift = await Read<ShiftResponse>(await driver.PostAsJsonAsync(Root + "/shifts", new OpenShiftRequest(Guid.NewGuid(), vehicle.UnitId, vehicle.Id)));
        var product = await Read<ProductResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/products", new CreateProductRequest("TESTE", "PRODUTO TESTE", 120, 300, 180)));
        var address = new AddressDetails("01001000", "RUA FICTÍCIA", "10", "CENTRO", "CURITIBA", "PR");
        var customer = await Read<CustomerResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/customers", new CreateCustomerRequest("CLIENTE FICTÍCIO", "41999993333",
            [new(null, "CASA", address, true, Location: new(-25.41, -49.31, "manual", address))])));
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/inventory/movements", new CreateStockMovementRequest(Guid.NewGuid(), shift.UnitId, product.Id, "entry", 20, 0, "ESTOQUE INICIAL", 0))).EnsureSuccessStatusCode();
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/cargo", new TransferCargoRequest(Guid.NewGuid(), product.Id, "load", 10, 0, "CARGA INICIAL", 0, 1))).EnsureSuccessStatusCode();
        var orders = new List<OrderResponse>();
        for (var i = 0; i < count; i++) orders.Add(await Assign(shift, product, customer));
        (await driver.PutAsJsonAsync(Root + $"/shifts/{shift.Id}/position", new ReportPositionRequest(-25.4, -49.3, 5, DateTimeOffset.UtcNow, true))).EnsureSuccessStatusCode();
        return (driver, shift, product, customer, orders.ToArray());
    }
    private async Task<OrderResponse> Assign(ShiftResponse shift, ProductResponse product, CustomerResponse customer)
    {
        var order = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(),
            new(shift.UnitId, customer.Id, customer.Addresses[0].Id, "phone", "on_delivery", "pix", [new(product.Id, "exchange", 2, 0, product.Version)]))));
        return await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + $"/orders/{order.Id}/assign", new AssignOrderRequest(Guid.NewGuid(), shift.Id, order.Version)));
    }
    private string Path(ShiftResponse shift) => Root + $"/shifts/{shift.Id}/itinerary";
    private async Task<MapRealtimeTests.MapSocket> Socket(HttpClient client, string path, bool subscribed = false)
    {
        var socket = fixture.Factory.Server.CreateWebSocketClient();
        socket.ConfigureRequest = r => r.Headers.Authorization = client.DefaultRequestHeaders.Authorization!.ToString();
        var connection = new MapRealtimeTests.MapSocket(await socket.ConnectAsync(new Uri("wss://localhost" + path), default));
        await connection.Handshake(subscribed); return connection;
    }
    private static async Task<DriverNotice> Notice(MapRealtimeTests.MapSocket socket, string kind)
    {
        var message = await socket.Event(); Assert.Equal("DriverNotice", message.GetProperty("target").GetString());
        var notice = message.GetProperty("arguments")[0].Deserialize<DriverNotice>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(kind, notice.Kind); return notice;
    }
    [Fact]
    public async Task Assignment_and_withdrawal_notify_only_the_recipient_after_commit_and_replays_and_conflicts_are_silent()
    {
        var (driver, shift, product, customer, _) = await Setup(0); using var cleanup = driver;
        using var app = await Socket(driver, Root + $"/shifts/{shift.Id}/location-live");
        var vehicle = await Read<VehicleResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/vehicles", new CreateVehicleRequest("OUTRA MOTO", "OUT1A23", "motorcycle", shift.UnitId)));
        var otherShift = await Read<ShiftResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/shifts", new OpenShiftRequest(Guid.NewGuid(), shift.UnitId, vehicle.Id)));
        using var other = await Socket(fixture.OwnerA, Root + $"/shifts/{otherShift.Id}/location-live");
        using var central = await Socket(fixture.OwnerA, Root + $"/operation-map/live?unitId={shift.UnitId}", true);
        var order = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(),
            new(shift.UnitId, customer.Id, customer.Addresses[0].Id, "phone", "on_delivery", "pix", [new(product.Id, "exchange", 2, 0, product.Version)]))));
        var request = new AssignOrderRequest(Guid.NewGuid(), shift.Id, order.Version);
        var assigned = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + $"/orders/{order.Id}/assign", request));
        var notice = await Notice(app, "assigned");
        Assert.Equal(request.OperationId, notice.Id); Assert.Equal(driverUserId, notice.RecipientUserId);
        Assert.Equal(fixture.CompanyA.Id, notice.TenantId); Assert.Equal(shift.UnitId, notice.UnitId); Assert.Equal(shift.Id, notice.ShiftId);
        Assert.Equal(order.Id, notice.OrderId); Assert.Equal(order.Number, notice.OrderNumber); Assert.Equal(assigned.Dispatches![0].Id, notice.DispatchId);
        Assert.Equal("ItineraryChanged", (await app.Event()).GetProperty("target").GetString());
        Assert.Equal("ItineraryChanged", (await central.Event()).GetProperty("target").GetString());
        Assert.Contains((await driver.GetFromJsonAsync<ItineraryResponse>(Path(shift)))!.Stops, s => s.OrderId == notice.OrderId && s.DispatchId == notice.DispatchId);
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/orders/{order.Id}/assign", request)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(Root + $"/orders/{order.Id}/assign", request with { OperationId = Guid.NewGuid() })).StatusCode);
        await app.NoEvent(); await other.NoEvent(); await central.NoEvent();
        var withdrawal = new UnassignOrderRequest(Guid.NewGuid(), assigned.Version, "REORGANIZAR ENTREGAS", notice.DispatchId);
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/orders/{order.Id}/unassign", withdrawal)).EnsureSuccessStatusCode();
        var removed = await Notice(app, "withdrawn"); Assert.Equal(withdrawal.OperationId, removed.Id); Assert.Equal(order.Id, removed.OrderId);
        Assert.Equal("ItineraryChanged", (await app.Event()).GetProperty("target").GetString());
        Assert.Equal("ItineraryChanged", (await central.Event()).GetProperty("target").GetString());
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/orders/{order.Id}/unassign", withdrawal)).EnsureSuccessStatusCode();
        await app.NoEvent(); await other.NoEvent(); await central.NoEvent();
        // An already-open connection is reauthorized before every operational notice.
        var context = new TenantContext();
        await using (var db = fixture.OpenRuntimeContext(context))
        {
            await using var tx = await TenantTransaction.BeginAsync(db, fixture.UserA, default);
            await TenantTransaction.SelectTenantAsync(db, context, fixture.CompanyA.Id, fixture.UserA, default);
            var member = await db.Memberships.SingleAsync(m => m.UserId == driverUserId);
            member.IsActive = false; member.Version++; await db.SaveChangesAsync(); await tx.CommitAsync();
        }
        using var scope = fixture.Factory.Services.CreateScope();
        var publisher = scope.ServiceProvider.GetRequiredService<ItineraryChangePublisher>();
        await publisher.PublishNoticeAsync(notice with { Id = Guid.NewGuid() }, default);
        await app.NoEvent(); await other.NoEvent();
    }

    [Fact]
    public async Task Central_and_driver_share_order_and_route_without_changing_business_versions_and_GPS_does_not_change_plan()
    {
        var (driver, shift, _, _, orders) = await Setup(); using var cleanup = driver;
        var path = Path(shift);
        var plan = (await fixture.OwnerA.GetFromJsonAsync<ItineraryResponse>(path))!;
        Assert.True(plan.CanEdit); Assert.Equal(orders.Select(o => o.Dispatches![0].Id), plan.Stops.Select(s => s.DispatchId));
        var reversed = plan.Stops.Reverse().Select(s => s.DispatchId).ToArray();
        var saved = await Read<ItineraryResponse>(await fixture.OwnerA.PutAsJsonAsync(path, new ReorderItineraryRequest(plan.Version, reversed)));
        Assert.Equal(reversed, saved.Stops.Select(s => s.DispatchId));
        var own = (await driver.GetFromJsonAsync<ItineraryResponse>(path))!;
        Assert.True(own.CanEdit); Assert.Equal(saved.Version, own.Version);
        var route = await Read<MapRouteResponse>(await driver.PostAsJsonAsync(path + "/route", new { }));
        Assert.Equal(saved.Version, route.ItineraryVersion); Assert.Equal(reversed, route.Stops!.Select(s => s.DispatchId));
        Assert.Equal(2, planner.Waypoints.Length); Assert.Equal(new RouteLocation(-25.4, -49.3), planner.Waypoints[0]); // Same address, distinct delivery stops.
        Assert.Equal("motorcycle", planner.Mode); Assert.Equal(1, planner.Calls);
        (await driver.PostAsJsonAsync(path + "/route", new { })).EnsureSuccessStatusCode(); Assert.Equal(1, planner.Calls);
        foreach (var old in orders)
        {
            var current = (await fixture.OwnerA.GetFromJsonAsync<OrderResponse>(Root + $"/orders/{old.Id}"))!;
            Assert.Equal(old.Version, current.Version); Assert.Equal(old.Dispatches![0].Version, current.Dispatches![0].Version);
        }
        var changed = await Read<ItineraryResponse>(await driver.PutAsJsonAsync(path, new ReorderItineraryRequest(saved.Version, reversed.Reverse().ToArray())));
        Assert.Equal(plan.Stops.Select(s => s.DispatchId), changed.Stops.Select(s => s.DispatchId));
        (await driver.PutAsJsonAsync(Root + $"/shifts/{shift.Id}/position", new ReportPositionRequest(-25.401, -49.301, 5, DateTimeOffset.UtcNow, true))).EnsureSuccessStatusCode();
        Assert.Equal(changed.Version, (await driver.GetFromJsonAsync<ItineraryResponse>(path))!.Version);
    }
    [Fact]
    public async Task Stale_reorder_is_rejected_replay_is_safe_and_new_and_partial_trips_append_without_restoring_completed_stops()
    {
        var (driver, shift, product, customer, orders) = await Setup(); using var cleanup = driver;
        var path = Path(shift); var initial = (await driver.GetFromJsonAsync<ItineraryResponse>(path))!;
        var request = new ReorderItineraryRequest(initial.Version, initial.Stops.Reverse().Select(s => s.DispatchId).ToArray());
        var sorted = await Read<ItineraryResponse>(await driver.PutAsJsonAsync(path, request));
        var replay = await Read<ItineraryResponse>(await driver.PutAsJsonAsync(path, request)); Assert.Equal(sorted.Version, replay.Version);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PutAsJsonAsync(path,
            new ReorderItineraryRequest(initial.Version, [initial.Stops[1].DispatchId, initial.Stops[0].DispatchId, initial.Stops[2].DispatchId]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await driver.PutAsJsonAsync(path, request with { DispatchIds = [request.DispatchIds[0], request.DispatchIds[0]] })).StatusCode);
        var extra = await Assign(shift, product, customer);
        var expanded = (await driver.GetFromJsonAsync<ItineraryResponse>(path))!;
        Assert.Equal(extra.Dispatches![0].Id, expanded.Stops[^1].DispatchId);
        var first = orders.Single(o => o.Id == expanded.Stops[0].OrderId); var trip = first.Dispatches![0];
        var deliveryPath = Root + $"/orders/{first.Id}/dispatches/{trip.Id}";
        var started = await Read<DeliveryReceiptResponse>(await driver.PostAsJsonAsync(deliveryPath + "/start", new StartDeliveryRequest(Guid.NewGuid(), trip.Version, DateTimeOffset.UtcNow)));
        var complete = new CompleteDeliveryRequest(Guid.NewGuid(), started.Version, DateTimeOffset.UtcNow, [new(trip.Items[0].Id, 1, 1)], 120, "pix");
        var receipt = await Read<DeliveryReceiptResponse>(await driver.PostAsJsonAsync(deliveryPath + "/complete", complete));
        (await driver.PostAsJsonAsync(deliveryPath + "/complete", complete)).EnsureSuccessStatusCode();
        var next = (await driver.GetFromJsonAsync<ItineraryResponse>(path))!;
        Assert.DoesNotContain(next.Stops, s => s.DispatchId == trip.Id); Assert.Equal(receipt.NextTrip!.Id, next.Stops[^1].DispatchId);
        Assert.Equal(4, next.Stops.Length);
        var remove = orders[1];
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/orders/{remove.Id}/unassign", new UnassignOrderRequest(Guid.NewGuid(), remove.Version, "OUTRO ENTREGADOR", remove.Dispatches![0].Id))).EnsureSuccessStatusCode();
        Assert.DoesNotContain((await driver.GetFromJsonAsync<ItineraryResponse>(path))!.Stops, s => s.DispatchId == remove.Dispatches[0].Id);
    }
    [Fact]
    public async Task Foreign_shift_company_and_unit_are_hidden_and_reorder_cannot_inject_a_foreign_dispatch()
    {
        var (driver, shift, _, _, _) = await Setup(); using var cleanup = driver;
        var stranger = await fixture.NewUserAsync(); using var other = stranger.Client;
        var role = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!.Single(r => r.Name == "Entregador");
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(stranger.Id, role.Id, false, [shift.UnitId]))).EnsureSuccessStatusCode();
        var path = Path(shift); var plan = (await driver.GetFromJsonAsync<ItineraryResponse>(path))!;
        foreach (var client in new[] { other, fixture.OwnerB })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(path + "/route", new { })).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync(path, new ReorderItineraryRequest(plan.Version, []))).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Conflict, (await driver.PutAsJsonAsync(path, new ReorderItineraryRequest(plan.Version, [Guid.NewGuid()]))).StatusCode);
        var context = new TenantContext(); await using var db = fixture.OpenRuntimeContext(context);
        await using var tx = await TenantTransaction.BeginAsync(db, fixture.UserA, default);
        await TenantTransaction.SelectTenantAsync(db, context, fixture.CompanyA.Id, fixture.UserA, default);
        var denied = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO shift_itinerary_stops (tenant_id,unit_id,shift_id,dispatch_id,position) VALUES ({fixture.CompanyB.Id},{shift.UnitId},{shift.Id},{plan.Stops[0].DispatchId},0)"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
    }
    [Fact]
    public async Task Committed_reordering_reaches_own_central_and_driver_sockets_and_never_another_company()
    {
        var (driver, shift, _, _, _) = await Setup(); using var cleanup = driver;
        using var central = await Socket(fixture.OwnerA, Root + $"/operation-map/live?unitId={shift.UnitId}", true);
        using var app = await Socket(driver, Root + $"/shifts/{shift.Id}/location-live", false);
        using var foreign = await Socket(fixture.OwnerB, $"/api/v1/tenants/{fixture.CompanyB.Id}/operation-map/live?unitId={fixture.CompanyB.InitialUnitId}", true);
        var path = Path(shift); var plan = (await driver.GetFromJsonAsync<ItineraryResponse>(path))!;
        var order = plan.Stops.Reverse().Select(s => s.DispatchId).ToArray();
        (await fixture.OwnerA.PutAsJsonAsync(path, new ReorderItineraryRequest(plan.Version, order))).EnsureSuccessStatusCode();
        var notice = await Notice(app, "itinerary_reordered");
        Assert.Equal(driverUserId, notice.RecipientUserId); Assert.Null(notice.OrderId);
        foreach (var connection in new[] { central, app })
        {
            var message = await connection.Event(); Assert.Equal("ItineraryChanged", message.GetProperty("target").GetString());
            var change = message.GetProperty("arguments")[0].Deserialize<MapItineraryChanged>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            Assert.Equal(new MapItineraryChanged(fixture.CompanyA.Id, shift.UnitId, shift.Id), change);
        }
        var shared = (await driver.GetFromJsonAsync<ItineraryResponse>(path))!; Assert.Equal(order, shared.Stops.Select(s => s.DispatchId));
        (await driver.PutAsJsonAsync(path, new ReorderItineraryRequest(shared.Version, order))).EnsureSuccessStatusCode();
        await central.NoEvent(); await app.NoEvent(); await foreign.NoEvent();
        (await driver.PutAsJsonAsync(path, new ReorderItineraryRequest(shared.Version, order.Reverse().ToArray()))).EnsureSuccessStatusCode();
        Assert.Equal("ItineraryChanged", (await app.Event()).GetProperty("target").GetString());
        Assert.Equal("ItineraryChanged", (await central.Event()).GetProperty("target").GetString());
        await app.NoEvent(); await foreign.NoEvent();
    }
    [Fact]
    public async Task Missing_destination_and_revoked_access_never_return_a_cached_itinerary_route()
    {
        var (driver, shift, product, _, _) = await Setup(); using var cleanup = driver;
        var path = Path(shift);
        (await driver.PostAsJsonAsync(path + "/route", new { })).EnsureSuccessStatusCode(); Assert.Equal(1, planner.Calls);
        var unlocated = await Read<CustomerResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/customers", new CreateCustomerRequest("SEM LOCALIZAÇÃO", "41999994444",
            [new(null, "CASA", new("01001000", "RUA TESTE", "20", "CENTRO", "CURITIBA", "PR"), true)])));
        await Assign(shift, product, unlocated);
        Assert.Equal(HttpStatusCode.Conflict, (await driver.PostAsJsonAsync(path + "/route", new { })).StatusCode);
        Assert.Equal(1, planner.Calls);
        var context = new TenantContext();
        await using (var db = fixture.OpenRuntimeContext(context))
        {
            await using var tx = await TenantTransaction.BeginAsync(db, fixture.UserA, default);
            await TenantTransaction.SelectTenantAsync(db, context, fixture.CompanyA.Id, fixture.UserA, default);
            var userId = await db.OperationalShifts.Where(s => s.Id == shift.Id).Select(s => s.DriverUserId).SingleAsync();
            var membership = await db.Memberships.SingleAsync(m => m.UserId == userId);
            membership.IsActive = false; membership.Version++; await db.SaveChangesAsync(); await tx.CommitAsync();
        }
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.PostAsJsonAsync(path + "/route", new { })).StatusCode);
        Assert.Equal(1, planner.Calls);
    }
    private sealed class Planner : IRoutePlanner
    {
        public bool Available => true;
        public int Calls; public RouteLocation[] Waypoints = []; public string? Mode;
        public Task<PlannedRoute?> CalculateAsync(RouteLocation origin, RouteLocation destination, string mode, CancellationToken ct) =>
            CalculateAsync(new[] { origin, destination }, mode, ct);
        public Task<PlannedRoute?> CalculateAsync(IReadOnlyList<RouteLocation> points, string mode, CancellationToken ct)
        {
            Calls++; Waypoints = points.ToArray(); Mode = mode;
            return Task.FromResult<PlannedRoute?>(new([points.Select(p => new[] { p.Longitude, p.Latitude }).ToArray()], 2500, 400));
        }
    }
}
