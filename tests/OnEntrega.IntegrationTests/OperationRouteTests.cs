using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using OnEntrega.Application.Access;
using OnEntrega.Application.Maps;
using OnEntrega.Contracts.V1;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.IntegrationTests;

public sealed class OperationRouteTests : IAsyncLifetime
{
    private readonly Planner planner = new();
    private readonly AccessFixture fixture;
    public OperationRouteTests() => fixture = new() { RoutePlanner = planner };
    public Task InitializeAsync() => fixture.InitializeAsync();
    public Task DisposeAsync() => fixture.DisposeAsync();
    private string Root => $"/api/v1/tenants/{fixture.CompanyA.Id}";
    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
    private async Task<(OrderResponse Order, ShiftResponse Shift)> Setup(string type = "motorcycle", HttpClient? driver = null)
    {
        var unit = fixture.CompanyA.InitialUnitId;
        var product = await Read<ProductResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/products", new CreateProductRequest("ROTA", "PRODUTO ROTA", 10m, null, null)));
        var customer = await Read<CustomerResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/customers", new CreateCustomerRequest("CLIENTE ROTA", "41999997777",
            [new(null, "CASA", new("80000000", "RUA TESTE", "10", "CENTRO", "CURITIBA", "PR"), true)])));
        var order = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(),
            new(unit, customer.Id, customer.Addresses[0].Id, "whatsapp", "on_delivery", "pix", [new(product.Id, "exchange", 1, 0, product.Version)]))));
        var vehicle = await Read<VehicleResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/vehicles", new CreateVehicleRequest("VEICULO ROTA", "ROT1A23", type, unit)));
        var shift = await Read<ShiftResponse>(await (driver ?? fixture.OwnerA).PostAsJsonAsync(Root + "/shifts", new OpenShiftRequest(Guid.NewGuid(), unit, vehicle.Id)));
        return (order, shift);
    }
    [Fact]
    public async Task Routing_is_tenant_scoped_uses_saved_points_and_rechecks_access_before_cache()
    {
        var (order, shift) = await Setup(); var path = Root + $"/orders/{order.Id}/route";
        var request = new MapRouteRequest(shift.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.PostAsJsonAsync(path, request)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(path, request)).StatusCode);
        (await fixture.OwnerA.PutAsJsonAsync(Root + $"/orders/{order.Id}/destination", new ConfirmDestinationRequest(-25.41, -49.31, order.Version, 0))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(path, request)).StatusCode);
        Assert.Equal(0, planner.Calls);
        (await fixture.OwnerA.PutAsJsonAsync(Root + $"/shifts/{shift.Id}/position", new ReportPositionRequest(-25.4, -49.3, 5, DateTimeOffset.UtcNow))).EnsureSuccessStatusCode();
        var result = await Read<MapRouteResponse>(await fixture.OwnerA.PostAsJsonAsync(path, request));
        Assert.Equal(new MapPoint(-25.4, -49.3), result.Origin); Assert.Equal(new MapPoint(-25.41, -49.31), result.Destination);
        Assert.Equal("motorcycle", result.Mode); Assert.Equal(order.Id, result.OrderId); Assert.Equal(shift.Id, result.ShiftId);
        Assert.Equal(1, planner.Calls);
        (await fixture.OwnerA.PostAsJsonAsync(path, request)).EnsureSuccessStatusCode(); Assert.Equal(1, planner.Calls);
        // A new GPS position must not reuse the old geometry.
        (await fixture.OwnerA.PutAsJsonAsync(Root + $"/shifts/{shift.Id}/position", new ReportPositionRequest(-25.401, -49.3, 5, DateTimeOffset.UtcNow.AddSeconds(1)))).EnsureSuccessStatusCode();
        result = await Read<MapRouteResponse>(await fixture.OwnerA.PostAsJsonAsync(path, request));
        Assert.Equal(-25.401, result.Origin.Latitude); Assert.Equal(2, planner.Calls);
        // Cancellation of the order blocks a cached route too.
        var current = (await fixture.OwnerA.GetFromJsonAsync<OrderResponse>(Root + $"/orders/{order.Id}"))!;
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/orders/{order.Id}/cancel", new CancelOrderRequest(Guid.NewGuid(), current.Version, "CANCELAMENTO TESTE"))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(path, request)).StatusCode);
        Assert.Equal(2, planner.Calls);
    }
    [Fact]
    public async Task Routing_handles_provider_failures_and_denies_other_units_and_closed_shifts()
    {
        var (order, shift) = await Setup("pickup"); var path = Root + $"/orders/{order.Id}/route"; var request = new MapRouteRequest(shift.Id);
        (await fixture.OwnerA.PutAsJsonAsync(Root + $"/orders/{order.Id}/destination", new ConfirmDestinationRequest(-25.41, -49.31, order.Version, 0))).EnsureSuccessStatusCode();
        (await fixture.OwnerA.PutAsJsonAsync(Root + $"/shifts/{shift.Id}/position", new ReportPositionRequest(-25.4, -49.3, 5, DateTimeOffset.UtcNow))).EnsureSuccessStatusCode();
        planner.Fail = true;
        var failure = await fixture.OwnerA.PostAsJsonAsync(path, request); Assert.Equal(HttpStatusCode.ServiceUnavailable, failure.StatusCode);
        Assert.DoesNotContain("provider-secret", await failure.Content.ReadAsStringAsync()); Assert.Equal("light_truck", planner.Mode);
        planner.Fail = false; planner.Empty = true;
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await fixture.OwnerA.PostAsJsonAsync(path, request)).StatusCode);
        planner.Empty = false;
        (await fixture.OwnerA.PostAsJsonAsync(path, request)).EnsureSuccessStatusCode();
        var another = await Read<UnitResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("OUTRA BASE", "RUA OUTRA, 10")));
        var person = await fixture.NewUserAsync(); using var limited = person.Client;
        var roles = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!;
        var manager = roles.First(r => r.Permissions.Contains("orders.read") && r.Permissions.Contains("shifts.read"));
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(person.Id, manager.Id, false, [another.Id]))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await limited.PostAsJsonAsync(path, request)).StatusCode);
        var courierPerson = await fixture.NewUserAsync(); using var courier = courierPerson.Client;
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(courierPerson.Id, roles.Single(r => r.Name == "Entregador").Id, false, [fixture.CompanyA.InitialUnitId]))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await courier.PostAsJsonAsync(path, request)).StatusCode);
        var closing = await Read<ShiftResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/close-requests", new RequestShiftCloseRequest(shift.Version)));
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.PostAsJsonAsync(path, request)).StatusCode);
        Assert.Equal(3, planner.Calls);
        Assert.Equal("closing", closing.Status);
    }
    [Fact]
    public async Task Cached_routes_still_reject_old_or_future_gps_and_revoked_driver_permission()
    {
        var (order, shift) = await Setup(); var path = Root + $"/orders/{order.Id}/route"; var request = new MapRouteRequest(shift.Id);
        (await fixture.OwnerA.PutAsJsonAsync(Root + $"/orders/{order.Id}/destination", new ConfirmDestinationRequest(-25.41, -49.31, order.Version, 0))).EnsureSuccessStatusCode();
        (await fixture.OwnerA.PutAsJsonAsync(Root + $"/shifts/{shift.Id}/position", new ReportPositionRequest(-25.4, -49.3, 5, DateTimeOffset.UtcNow))).EnsureSuccessStatusCode();
        (await fixture.OwnerA.PostAsJsonAsync(path, request)).EnsureSuccessStatusCode();
        foreach (var offset in new[] { -180, 60, 0 })
        {
            var context = new TenantContext();
            await using (var db = fixture.OpenRuntimeContext(context))
            {
                await using var tx = await TenantTransaction.BeginAsync(db, fixture.UserA, default);
                await TenantTransaction.SelectTenantAsync(db, context, fixture.CompanyA.Id, fixture.UserA, default);
                var current = await db.OperationalShifts.SingleAsync(s => s.Id == shift.Id);
                current.LocationCapturedAt = DateTimeOffset.UtcNow.AddSeconds(offset);
                if (offset == 0) await db.RolePermissions.Where(p => p.Permission == "shifts.operate"
                    && db.MembershipRoles.Any(r => r.RoleId == p.RoleId && r.MembershipId == current.MembershipId)).ExecuteDeleteAsync();
                await db.SaveChangesAsync(); await tx.CommitAsync();
            }
            var response = await fixture.OwnerA.PostAsJsonAsync(path, request);
            Assert.Equal(offset == 0 ? HttpStatusCode.NotFound : HttpStatusCode.Conflict, response.StatusCode);
            if (offset != 0) Assert.Contains("localização recente", await response.Content.ReadAsStringAsync());
            Assert.Equal(1, planner.Calls);
        }
    }
    [Fact]
    public async Task App_routes_require_own_active_trip_without_granting_central_map_permissions()
    {
        var role = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!.Single(r => r.Name == "Entregador");
        var person = await fixture.NewUserAsync(); using var driver = person.Client;
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(person.Id, role.Id, false, [fixture.CompanyA.InitialUnitId]))).EnsureSuccessStatusCode();
        var (order, shift) = await Setup(driver: driver);
        (await fixture.OwnerA.PutAsJsonAsync(Root + $"/orders/{order.Id}/destination", new ConfirmDestinationRequest(-25.41, -49.31, order.Version, 0))).EnsureSuccessStatusCode();
        (await driver.PutAsJsonAsync(Root + $"/shifts/{shift.Id}/position", new ReportPositionRequest(-25.4, -49.3, 5, DateTimeOffset.UtcNow))).EnsureSuccessStatusCode();
        var current = (await fixture.OwnerA.GetFromJsonAsync<OrderResponse>(Root + $"/orders/{order.Id}"))!;
        var assigned = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + $"/orders/{order.Id}/assign", new AssignOrderRequest(Guid.NewGuid(), shift.Id, current.Version)));
        var trip = Assert.Single(assigned.Dispatches!); var path = Root + $"/orders/{order.Id}/dispatches/{trip.Id}/route";
        Assert.Equal(HttpStatusCode.Forbidden, (await driver.PostAsJsonAsync(Root + $"/orders/{order.Id}/route", new MapRouteRequest(shift.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.PostAsJsonAsync(path, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.PostAsJsonAsync(path, new { })).StatusCode);
        var route = await Read<MapRouteResponse>(await driver.PostAsJsonAsync(path, new { }));
        Assert.Equal(order.Id, route.OrderId); Assert.Equal(shift.Id, route.ShiftId); Assert.Equal("motorcycle", route.Mode);
        var queue = (await driver.GetFromJsonAsync<AssignedOrderPage>(Root + $"/shifts/{shift.Id}/orders?status=active"))!;
        Assert.Equal(-25.41, Assert.Single(queue.Items).Destination!.Latitude);
        (await driver.PostAsJsonAsync(path, new { })).EnsureSuccessStatusCode(); Assert.Equal(1, planner.Calls);
        var other = await fixture.NewUserAsync(); using var otherDriver = other.Client;
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(other.Id, role.Id, false, [fixture.CompanyA.InitialUnitId]))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await otherDriver.PostAsJsonAsync(path, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await driver.PostAsJsonAsync(Root + $"/orders/{Guid.NewGuid()}/dispatches/{trip.Id}/route", new { })).StatusCode);
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/orders/{order.Id}/unassign", new UnassignOrderRequest(Guid.NewGuid(), assigned.Version, "RETIRADA TESTE", trip.Id))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await driver.PostAsJsonAsync(path, new { })).StatusCode); Assert.Equal(1, planner.Calls);
    }
    private sealed class Planner : IRoutePlanner
    {
        public bool Available => true;
        public int Calls; public bool Fail, Empty; public string? Mode;
        public Task<PlannedRoute?> CalculateAsync(RouteLocation origin, RouteLocation destination, string mode, CancellationToken ct)
        {
            Calls++; Mode = mode;
            if (Fail) throw new HttpRequestException("provider-secret");
            return Task.FromResult<PlannedRoute?>(Empty ? null : new([[ [origin.Longitude, origin.Latitude], [destination.Longitude, destination.Latitude] ]], 1700, 250));
        }
    }
}
