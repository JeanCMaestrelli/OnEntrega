using System.Net;
using System.Net.Http.Json;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Domain.Orders;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.IntegrationTests;

public sealed class OperationMapTests : IAsyncLifetime
{
    private readonly AccessFixture fixture = new();
    private string Root => $"/api/v1/tenants/{fixture.CompanyA.Id}";
    public Task InitializeAsync() => fixture.InitializeAsync();
    public Task DisposeAsync() => fixture.DisposeAsync();
    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
    private async Task<(OrderResponse Order, OrderDetailsRequest Details)> Order()
    {
        var p = await Read<ProductResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/products", new CreateProductRequest("MAP20", "AGUA 20L", 12m, 40m, 28m)));
        var c = await Read<CustomerResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/customers", new CreateCustomerRequest("CLIENTE MAPA", "41999997777",
            [new(null, "CASA", new("80000000", "RUA TESTE", "10", "CENTRO", "CURITIBA", "PR"), true)])));
        var details = new OrderDetailsRequest(fixture.CompanyA.InitialUnitId, c.Id, c.Addresses[0].Id, "whatsapp", "on_delivery", "pix", [new(p.Id, "exchange", 1, 0, p.Version)]);
        return (await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(), details))), details);
    }
    private async Task<ShiftResponse> Shift(HttpClient driver, Guid unit, string plate)
    {
        var vehicle = await Read<VehicleResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/vehicles", new CreateVehicleRequest("MOTO MAPA", plate, "motorcycle", unit)));
        return await Read<ShiftResponse>(await driver.PostAsJsonAsync(Root + "/shifts", new OpenShiftRequest(Guid.NewGuid(), unit, vehicle.Id)));
    }

    [Fact]
    public async Task Driver_pending_cargo_aggregates_all_active_trips_beyond_map_limit_and_refreshes_after_loading_or_withdrawal()
    {
        var (template, details) = await Order();
        var unit = template.UnitId; var gas = template.Items[0];
        var common = await Read<ProductResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/products",
            new CreateProductRequest("COMMON", "PRODUTO COMUM", null, null, null, Kind: "standard", UnitPrice: 15)));
        var shift = await Shift(fixture.OwnerA, unit, "PND1A23");
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/inventory/movements", new CreateStockMovementRequest(Guid.NewGuid(), unit, gas.ProductId, "entry", 20, 20, "INICIAL", 0))).EnsureSuccessStatusCode();
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/cargo", new TransferCargoRequest(Guid.NewGuid(), gas.ProductId, "load", 4, 1, "CARGA INICIAL", 0, 1))).EnsureSuccessStatusCode();

        // Older pending orders fill the visible map; the assigned orders below are deliberately outside it.
        var context = new TenantContext();
        await using (var db = fixture.OpenRuntimeContext(context))
        {
            await using var tx = await TenantTransaction.BeginAsync(db, fixture.UserA, default);
            await TenantTransaction.SelectTenantAsync(db, context, fixture.CompanyA.Id, fixture.UserA, default);
            for (var i = 0; i < 200; i++)
            {
                var id = Guid.NewGuid();
                db.Orders.Add(new Order {
                    TenantId = fixture.CompanyA.Id, Id = id, Number = 1000 + i, UnitId = unit,
                    CustomerId = template.CustomerId, CustomerAddressId = template.CustomerAddressId,
                    CustomerName = template.CustomerName, CustomerPhoneNumber = template.CustomerPhoneNumber,
                    Source = template.Source, PaymentTiming = template.PaymentTiming, PaymentMethod = template.PaymentMethod,
                    CreditPolicyVersion = template.CreditPolicyVersion, ContainerPolicyVersion = template.ContainerPolicyVersion,
                    AllowPayLaterSnapshot = template.AllowPayLaterSnapshot, AllowContainerReturnLaterSnapshot = template.AllowContainerReturnLaterSnapshot,
                    Total = gas.UnitPrice, CreatedAt = DateTimeOffset.UtcNow.AddDays(-1),
                    Address = new OrderAddress { Label = "CASA", PostalCode = "80000000", Street = "RUA TESTE", Number = "10", Neighborhood = "CENTRO", City = "CURITIBA", State = "PR" },
                    Items = [new OrderItem { TenantId = fixture.CompanyA.Id, OrderId = id, ProductId = gas.ProductId,
                        ProductName = gas.ProductName, ProductCode = gas.ProductCode, ProductVersion = gas.ProductVersion,
                        Mode = gas.Mode, Quantity = 1, UnitPrice = gas.UnitPrice, LineTotal = gas.UnitPrice }]
                });
            }
            await db.SaveChangesAsync(); await tx.CommitAsync();
        }
        var assigned = new List<OrderResponse>();
        foreach (var quantity in new[] { 2, 4 })
        {
            var order = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(), details with {
                Items = [new(gas.ProductId, "exchange", 3, 0, gas.ProductVersion), new(gas.ProductId, "empty_container", 2, 0, gas.ProductVersion), new(common.Id, "unit", quantity, 0, common.Version)]
            })));
            assigned.Add(await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + $"/orders/{order.Id}/assign", new AssignOrderRequest(Guid.NewGuid(), shift.Id, order.Version))));
        }
        async Task<MapDriver> Driver()
        {
            var map = await Read<OperationMapResponse>(await fixture.OwnerA.GetAsync(Root + "/operation-map"));
            Assert.Equal(203, map.TotalOrders); Assert.Equal(200, map.Orders.Length);
            Assert.DoesNotContain(map.Orders, o => assigned.Any(a => a.Id == o.Id));
            return Assert.Single(map.Drivers);
        }
        var row = await Driver();
        Assert.Equal(shift.VehicleName, row.VehicleName); Assert.Equal(shift.VehiclePlate, row.VehiclePlate);
        Assert.Equal(2, row.PendingCargo!.Length);
        Assert.Equal(new MapCargoPending(gas.ProductId, gas.ProductName, 2, 3), row.PendingCargo!.Single(p => p.ProductId == gas.ProductId));
        Assert.Equal(new MapCargoPending(common.Id, common.Name, 6, 0, "standard"), row.PendingCargo!.Single(p => p.ProductId == common.Id));
        var possession = Assert.Single(row.Cargo!); Assert.Equal(4, possession.ReservedFull); Assert.Equal(1, possession.ReservedEmpty);

        var person = await fixture.NewUserAsync(); using var attendant = person.Client;
        var role = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!.Single(r => r.Name == "Atendente");
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(person.Id, role.Id, false, [unit]))).EnsureSuccessStatusCode();
        var readOnlyMap = await Read<OperationMapResponse>(await attendant.GetAsync(Root + "/operation-map"));
        Assert.Equal(row.PendingCargo, Assert.Single(readOnlyMap.Drivers).PendingCargo);
        Assert.Equal(HttpStatusCode.Forbidden, (await attendant.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/cargo", new TransferCargoRequest(Guid.NewGuid(), gas.ProductId, "load", 0, 1, "SEM PERMISSAO", 1, 2))).StatusCode);

        var first = assigned[0];
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/orders/{first.Id}/unassign", new UnassignOrderRequest(Guid.NewGuid(), first.Version, "REPLANEJAMENTO", first.Dispatches![0].Id))).EnsureSuccessStatusCode();
        row = await Driver();
        Assert.Equal(new MapCargoPending(gas.ProductId, gas.ProductName, 0, 1), row.PendingCargo!.Single(p => p.ProductId == gas.ProductId));
        Assert.Equal(4, row.PendingCargo!.Single(p => p.ProductId == common.Id).MissingFull);
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/cargo", new TransferCargoRequest(Guid.NewGuid(), gas.ProductId, "load", 0, 1, "REPOSICAO", 1, 2))).EnsureSuccessStatusCode();
        row = await Driver(); Assert.Equal(common.Id, Assert.Single(row.PendingCargo!).ProductId);
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/inventory/movements", new CreateStockMovementRequest(Guid.NewGuid(), unit, common.Id, "entry", 10, 0, "INICIAL", 0))).EnsureSuccessStatusCode();
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/cargo", new TransferCargoRequest(Guid.NewGuid(), common.Id, "load", 4, 0, "REPOSICAO", 0, 1))).EnsureSuccessStatusCode();
        Assert.Empty((await Driver()).PendingCargo!);
    }

    [Fact]
    public async Task Vehicle_types_reach_available_vehicles_own_shift_and_map_without_inference_from_names()
    {
        var roles = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!;
        var driverRole = roles.Single(r => r.Name == "Entregador");
        var index = 0;
        foreach (var type in new[] { "motorcycle", "pickup", "other" })
        {
            var person = await fixture.NewUserAsync(); using var driver = person.Client;
            (await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(person.Id, driverRole.Id, false, [fixture.CompanyA.InitialUnitId]))).EnsureSuccessStatusCode();
            var vehicle = await Read<VehicleResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/vehicles", new CreateVehicleRequest(
                "NOME LIVRE", $"ICO{++index}A23", type, fixture.CompanyA.InitialUnitId)));
            var available = (await driver.GetFromJsonAsync<ShiftVehicleResponse[]>(Root + "/shifts/vehicles?unitId=" + vehicle.UnitId))!.Single(v => v.Id == vehicle.Id);
            Assert.Equal(type, available.Type);
            var shift = await Read<ShiftResponse>(await driver.PostAsJsonAsync(Root + "/shifts", new OpenShiftRequest(Guid.NewGuid(), vehicle.UnitId, vehicle.Id)));
            Assert.Equal(type, shift.VehicleType);
            Assert.Equal(type, (await driver.GetFromJsonAsync<ShiftResponse>(Root + "/shifts/mine"))!.VehicleType);
            var listed = (await fixture.OwnerA.GetFromJsonAsync<ShiftResponse[]>(Root + "/shifts?unitId=" + vehicle.UnitId))!.Single(s => s.Id == shift.Id);
            Assert.Equal(type, listed.VehicleType);
            var map = await Read<OperationMapResponse>(await fixture.OwnerA.GetAsync(Root + "/operation-map"));
            Assert.Equal(type, map.Drivers.Single(s => s.ShiftId == shift.Id).VehicleType);
            if (type == "motorcycle")
            {
                (await fixture.OwnerA.PutAsJsonAsync(Root + "/vehicles/" + vehicle.Id, new UpdateVehicleRequest(
                    vehicle.Name, vehicle.Plate, "pickup", vehicle.UnitId, true, vehicle.Version))).EnsureSuccessStatusCode();
                var current = (await driver.GetFromJsonAsync<ShiftResponse>(Root + "/shifts/mine"))!;
                Assert.Equal("pickup", current.VehicleType); Assert.Equal(shift.Version, current.Version);
            }
        }
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.GetAsync(Root + "/operation-map")).StatusCode);
        var other = await Read<OperationMapResponse>(await fixture.OwnerB.GetAsync($"/api/v1/tenants/{fixture.CompanyB.Id}/operation-map"));
        Assert.Empty(other.Drivers);
    }

    [Fact]
    public async Task Positions_are_owned_by_the_driver_monotonic_validated_and_do_not_change_shift_version()
    {
        var unit = fixture.CompanyA.InitialUnitId;
        var shift = await Shift(fixture.OwnerA, unit, "MAP1A23");
        var position = new ReportPositionRequest(-25.4, -49.2, 12, DateTimeOffset.UtcNow, true);
        var path = Root + $"/shifts/{shift.Id}/position";
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PutAsJsonAsync(path, position with { Latitude = 91 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PutAsJsonAsync(path, position with { CapturedAt = DateTimeOffset.UtcNow.AddMinutes(-3) })).StatusCode);
        (await fixture.OwnerA.PutAsJsonAsync(path, position)).EnsureSuccessStatusCode();
        var newer = position with { Latitude = -25.5, CapturedAt = DateTimeOffset.UtcNow.AddSeconds(1) };
        (await fixture.OwnerA.PutAsJsonAsync(path, newer)).EnsureSuccessStatusCode();
        var old = await Read<System.Text.Json.JsonElement>(await fixture.OwnerA.PutAsJsonAsync(path, position));
        Assert.False(old.GetProperty("accepted").GetBoolean());
        var map = await Read<OperationMapResponse>(await fixture.OwnerA.GetAsync(Root + "/operation-map?unitId=" + unit));
        var row = Assert.Single(map.Drivers); Assert.Equal(-25.5, row.Position!.Latitude); Assert.True(row.IsMocked);
        var current = (await fixture.OwnerA.GetFromJsonAsync<ShiftResponse[]>(Root + "/shifts?unitId=" + unit))!.Single();
        Assert.Equal(shift.Version, current.Version);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.PutAsJsonAsync(path, newer)).StatusCode);
        var driver = await fixture.NewUserAsync(); using var client = driver.Client;
        var role = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!.Single(r => r.Name == "Entregador");
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(driver.Id, role.Id, false, [unit]))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync(path, newer)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Root + "/operation-map")).StatusCode);
        var own = await Shift(client, unit, "MAP2A23");
        (await client.PutAsJsonAsync(Root + $"/shifts/{own.Id}/position", position with { CapturedAt = DateTimeOffset.UtcNow })).EnsureSuccessStatusCode();
        var closing = await Read<ShiftResponse>(await client.PostAsJsonAsync(Root + $"/shifts/{own.Id}/close-requests", new RequestShiftCloseRequest(own.Version)));
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{own.Id}/confirm-close", new ConfirmShiftCloseRequest(closing.Version, true, "CONFERIDO"))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync(Root + $"/shifts/{own.Id}/position", position with { CapturedAt = DateTimeOffset.UtcNow })).StatusCode);
    }

    [Fact]
    public async Task Destinations_require_access_and_versions_and_remain_tied_to_the_order_address_snapshot()
    {
        var (order, details) = await Order(); var path = Root + $"/orders/{order.Id}/destination";
        var point = new ConfirmDestinationRequest(-25.4, -49.2, order.Version, 0);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PutAsJsonAsync(path, point with { Longitude = 181 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.PutAsJsonAsync(path, point)).StatusCode);
        (await fixture.OwnerA.PutAsJsonAsync(path, point)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PutAsJsonAsync(path, point)).StatusCode);
        var map = await Read<OperationMapResponse>(await fixture.OwnerA.GetAsync(Root + "/operation-map"));
        Assert.Equal(-25.4, Assert.Single(map.Orders).Destination!.Latitude);
        var changed = await Read<OrderResponse>(await fixture.OwnerA.PutAsJsonAsync(Root + $"/orders/{order.Id}", new UpdateOrderRequest(Guid.NewGuid(), Assert.Single(map.Orders).Version, details with { Notes = "OBSERVACAO" })));
        map = await Read<OperationMapResponse>(await fixture.OwnerA.GetAsync(Root + "/operation-map"));
        Assert.NotNull(Assert.Single(map.Orders).Destination);
        var customer = await Read<CustomerResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/customers", new CreateCustomerRequest("OUTRO CLIENTE", "41999997778",
            [new(null, "CASA", new("80000000", "OUTRA RUA", "20", "CENTRO", "CURITIBA", "PR"), true)])));
        (await fixture.OwnerA.PutAsJsonAsync(Root + $"/orders/{order.Id}", new UpdateOrderRequest(Guid.NewGuid(), changed.Version,
            details with { CustomerId = customer.Id, CustomerAddressId = customer.Addresses[0].Id }))).EnsureSuccessStatusCode();
        map = await Read<OperationMapResponse>(await fixture.OwnerA.GetAsync(Root + "/operation-map")); Assert.Null(Assert.Single(map.Orders).Destination);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.GetAsync(Root + "/operation-map")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.GetAsync(Root + "/operation-map?unitId=" + fixture.CompanyB.InitialUnitId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.PostAsync(path + "/search", null)).StatusCode);
    }

    [Fact]
    public async Task Requested_order_is_prioritised_without_changing_the_map_scope()
    {
        var (first, details) = await Order();
        var second = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(), details)));
        var map = await Read<OperationMapResponse>(await fixture.OwnerA.GetAsync(Root + $"/operation-map?unitId={first.UnitId}&orderId={second.Id}"));
        Assert.Equal(second.Id, map.Orders[0].Id);
        Assert.Equal(first.Id, map.Orders[1].Id);
        Assert.Equal(2, map.TotalOrders);
        var other = await Read<OperationMapResponse>(await fixture.OwnerB.GetAsync($"/api/v1/tenants/{fixture.CompanyB.Id}/operation-map?orderId={second.Id}"));
        Assert.Empty(other.Orders);
    }

    [Fact]
    public async Task Map_and_destination_search_do_not_expose_orders_or_drivers_from_other_units()
    {
        var (order, _) = await Order();
        await Shift(fixture.OwnerA, fixture.CompanyA.InitialUnitId, "MAP3A23");
        var other = await Read<UnitResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("OUTRA BASE", "OUTRA RUA, 20")));
        var person = await fixture.NewUserAsync(); using var client = person.Client;
        var role = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!.Single(r => r.Name == "Administrador");
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(person.Id, role.Id, false, [other.Id]))).EnsureSuccessStatusCode();
        var map = await Read<OperationMapResponse>(await client.GetAsync(Root + "/operation-map"));
        Assert.Equal(other.Id, Assert.Single(map.Units).Id); Assert.Empty(map.Orders); Assert.Empty(map.Drivers);
        var requested = await Read<OperationMapResponse>(await client.GetAsync(Root + $"/operation-map?unitId={other.Id}&orderId={order.Id}"));
        Assert.Empty(requested.Orders);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Root + "/operation-map?unitId=" + fixture.CompanyA.InitialUnitId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync(Root + $"/orders/{order.Id}/destination", new ConfirmDestinationRequest(-25, -49, order.Version, 0))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(Root + $"/orders/{order.Id}/destination/search", null)).StatusCode);
    }
}
