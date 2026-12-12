using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.IntegrationTests;

public sealed class StandardProductTests : IAsyncLifetime
{
    private readonly AccessFixture fixture = new();
    private string Root => $"/api/v1/tenants/{fixture.CompanyA.Id}";
    private Guid Unit => fixture.CompanyA.InitialUnitId;
    public Task InitializeAsync() => fixture.InitializeAsync();
    public Task DisposeAsync() => fixture.DisposeAsync();
    private static async Task<T> Read<T>(HttpResponseMessage response)
    { using (response) { response.EnsureSuccessStatusCode(); return (await response.Content.ReadFromJsonAsync<T>())!; } }
    private async Task<ProductResponse> Common(string code = "CARVAO") => await Read<ProductResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/products",
        new CreateProductRequest(code, "CARVÃO PARA CHURRASCO 3 KG", null, null, null, Kind: "standard", UnitPrice: 12.50m)));
    private async Task<ShiftResponse> Shift()
    {
        var v = await Read<VehicleResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/vehicles", new CreateVehicleRequest("MOTO TESTE", "CAR1A23", "motorcycle", Unit)));
        return await Read<ShiftResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/shifts", new OpenShiftRequest(Guid.NewGuid(), Unit, v.Id)));
    }
    private async Task Load(ShiftResponse shift, ProductResponse product, int quantity)
    {
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/inventory/movements", new CreateStockMovementRequest(Guid.NewGuid(), Unit, product.Id, "entry", quantity * 2, 0, "ESTOQUE INICIAL", 0))).EnsureSuccessStatusCode();
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/cargo", new TransferCargoRequest(Guid.NewGuid(), product.Id, "load", quantity, 0, "CARREGAMENTO", 0, 1))).EnsureSuccessStatusCode();
    }
    private async Task<CustomerResponse> Customer() => await Read<CustomerResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/customers", new CreateCustomerRequest(
        "CLIENTE TESTE", "41988889999", [new(null, "CASA", new("82030240", "RUA TESTE", "10", "CENTRO", "CURITIBA", "PR"), true)], AllowContainerReturnLater: true)));
    [Fact]
    public async Task Common_products_have_one_positive_price_immutable_kind_and_separate_tenant_scope()
    {
        var p = await Common(); Assert.Equal("standard", p.Kind); Assert.Equal(12.50m, p.UnitPrice); Assert.Null(p.ExchangePrice);
        foreach (var price in new decimal?[] { null, 0, -1, 1.111m, 10000000000m })
            Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(Root + "/products", new CreateProductRequest("INVALID", "CARVÃO", null, null, null, Kind: "standard", UnitPrice: price))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(Root + "/products", new CreateProductRequest("INVALID", "CARVÃO", 10, null, null, Kind: "standard", UnitPrice: 10))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(Root + "/products", new CreateProductRequest("INVALID", "CARVÃO", 10, null, null, UnitPrice: 10))).StatusCode);
        var edit = new UpdateProductRequest(p.Code, p.Name, null, null, null, true, p.Version, "standard", 15.99m);
        var saved = await Read<ProductResponse>(await fixture.OwnerA.PutAsJsonAsync(Root + $"/products/{p.Id}", edit));
        Assert.Equal(15.99m, saved.UnitPrice); Assert.Equal(p.Id, saved.Id);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PutAsJsonAsync(Root + $"/products/{p.Id}", edit)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PutAsJsonAsync(Root + $"/products/{p.Id}", edit with { ExpectedVersion = saved.Version, Kind = "container", UnitPrice = null, ExchangePrice = 20 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.GetAsync($"/api/v1/tenants/{fixture.CompanyB.Id}/products/{p.Id}")).StatusCode);
        Assert.Equal("container", (await Read<ProductResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/products", new CreateProductRequest("GAS", "GÁS", 120, null, null)))).Kind);
        var draft = await Read<ProductResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/products", new CreateProductRequest("DRAFT", "CARVÃO INATIVO", null, null, null, false, "standard")));
        Assert.False(draft.IsActive); Assert.Null(draft.UnitPrice);
    }
    [Fact]
    public async Task Mixed_order_reserves_units_delivers_partially_replays_and_returns_remaining_cargo_without_container_debt()
    {
        var common = await Common(); var shift = await Shift(); await Load(shift, common, 10);
        var gas = await Read<ProductResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/products", new CreateProductRequest("GAS", "BOTIJÃO 13 KG", 120, null, null)));
        await Load(shift, gas, 5); var customer = await Customer();
        var details = new OrderDetailsRequest(Unit, customer.Id, customer.Addresses[0].Id, "phone", "on_delivery", "pix", [new(common.Id, "unit", 3, 0, common.Version), new(gas.Id, "exchange", 1, 0, gas.Version)]);
        var order = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(), details)));
        Assert.Equal(157.50m, order.Total); Assert.Equal("Entregar 3 unidade(s).", order.Items.Single(i => i.Mode == "unit").Instruction);
        var options = (await fixture.OwnerA.GetFromJsonAsync<AssignmentOptionResponse[]>(Root + $"/orders/{order.Id}/assignment-options"))!;
        var available = Assert.Single(options); Assert.True(available.CanFulfill);
        var units = available.Cargo.Single(c => c.ProductId == common.Id); Assert.Equal("standard", units.ProductKind); Assert.Equal(3, units.RequiredFull); Assert.Equal(0, units.RequiredEmpty);
        order = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + $"/orders/{order.Id}/assign", new AssignOrderRequest(Guid.NewGuid(), shift.Id, order.Version)));
        var trip = order.Dispatches![0]; var path = Root + $"/orders/{order.Id}/dispatches/{trip.Id}";
        var start = await Read<DeliveryReceiptResponse>(await fixture.OwnerA.PostAsJsonAsync(path + "/start", new StartDeliveryRequest(Guid.NewGuid(), trip.Version, DateTimeOffset.UtcNow)));
        var coalLine = trip.Items.Single(i => i.Mode == "unit"); var gasLine = trip.Items.Single(i => i.Mode == "exchange");
        var request = new CompleteDeliveryRequest(Guid.NewGuid(), start.Version, DateTimeOffset.UtcNow, [new(coalLine.Id, 1, 0), new(gasLine.Id, 1, 1)], 132.50m, "pix");
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(path + "/complete", request with { Items = [new(coalLine.Id, 1, 1), new(gasLine.Id, 1, 1)] })).StatusCode);
        var partial = await Read<DeliveryReceiptResponse>(await fixture.OwnerA.PostAsJsonAsync(path + "/complete", request));
        (await fixture.OwnerA.PostAsJsonAsync(path + "/complete", request)).EnsureSuccessStatusCode();
        var next = partial.NextTrip!; Assert.Single(next.Items); Assert.Equal("unit", next.Items[0].Mode); Assert.Equal(2, next.Items[0].Quantity);
        path = Root + $"/orders/{order.Id}/dispatches/{next.Id}";
        start = await Read<DeliveryReceiptResponse>(await fixture.OwnerA.PostAsJsonAsync(path + "/start", new StartDeliveryRequest(Guid.NewGuid(), next.Version, DateTimeOffset.UtcNow)));
        (await fixture.OwnerA.PostAsJsonAsync(path + "/complete", new CompleteDeliveryRequest(Guid.NewGuid(), start.Version, DateTimeOffset.UtcNow, [new(coalLine.Id, 2, 0)], 25, "pix"))).EnsureSuccessStatusCode();
        var final = (await fixture.OwnerA.GetFromJsonAsync<OrderResponse>(Root + $"/orders/{order.Id}"))!;
        Assert.Equal("delivered", final.Status); Assert.Equal(0, final.Obligations!.PendingContainers); Assert.Equal(0, final.Obligations.PendingPayment);
        var cargo = (await fixture.OwnerA.GetFromJsonAsync<CargoResponse>(Root + $"/shifts/{shift.Id}/cargo"))!;
        var coal = cargo.Balances.Single(b => b.ProductId == common.Id); Assert.Equal("standard", coal.ProductKind); Assert.Equal(7, coal.FullQuantity); Assert.Equal(0, coal.EmptyQuantity); Assert.Equal(0, coal.ReservedFull);
        Assert.Equal(2, cargo.Movements.Count(m => m.ProductId == common.Id && m.Kind == "delivery"));
        var baseBalance = (await fixture.OwnerA.GetFromJsonAsync<StockBalanceResponse>(Root + $"/inventory/balances/{common.Id}?unitId={Unit}"))!;
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/cargo", new TransferCargoRequest(Guid.NewGuid(), common.Id, "return", 7, 0, "DEVOLUÇÃO DO TURNO", coal.Version, baseBalance.Version))).EnsureSuccessStatusCode();
        Assert.Equal(17, (await fixture.OwnerA.GetFromJsonAsync<StockBalanceResponse>(Root + $"/inventory/balances/{common.Id}?unitId={Unit}"))!.FullQuantity);
    }
    [Fact]
    public async Task Common_goods_reject_empty_inventory_cargo_container_debts_and_container_sale_modes()
    {
        var p = await Common(); var shift = await Shift(); var customer = await Customer();
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(Root + "/inventory/movements", new CreateStockMovementRequest(Guid.NewGuid(), Unit, p.Id, "entry", 1, 1, "INVÁLIDO", 0))).StatusCode);
        await Load(shift, p, 10);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/cargo", new TransferCargoRequest(Guid.NewGuid(), p.Id, "return", 1, 1, "INVÁLIDO", 1, 2))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(Root + $"/customers/{customer.Id}/containers", new CreateContainerDebtRequest(Guid.NewGuid(), Unit, p.Id, 1, "INVÁLIDO"))).StatusCode);
        foreach (var mode in new[] { "exchange", "full_container", "empty_container" })
            Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(), new(Unit, customer.Id, customer.Addresses[0].Id, "phone", "on_delivery", "pix", [new(p.Id, mode, 1, 0, p.Version)])))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(), new(Unit, customer.Id, customer.Addresses[0].Id, "phone", "on_delivery", "pix", [new(p.Id, "unit", 1, 1, p.Version)])))).StatusCode);
        async Task Rejected(FormattableString sql, string constraint)
        {
            var context = new TenantContext(); await using var db = fixture.OpenRuntimeContext(context);
            await using var tx = await TenantTransaction.BeginAsync(db, fixture.UserA, default);
            await TenantTransaction.SelectTenantAsync(db, context, fixture.CompanyA.Id, fixture.UserA, default);
            var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(sql));
            Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState); Assert.Equal(constraint, error.ConstraintName);
        }
        await Rejected($"UPDATE unit_stock_balances SET empty_quantity=1 WHERE product_id={p.Id}", "ck_standard_no_containers");
        await Rejected($"UPDATE shift_cargo_balances SET empty_quantity=1 WHERE product_id={p.Id}", "ck_standard_no_containers");
        await Rejected($"UPDATE catalog_products SET kind='container',unit_price=NULL,exchange_price=10 WHERE id={p.Id}", "ck_product_kind_immutable");
    }
    [Fact]
    public async Task Unit_goods_transfer_between_drivers_keep_unit_metadata_and_pending_assignment_quantities()
    {
        var p = await Common(); var source = await Shift(); await Load(source, p, 10);
        var person = await fixture.NewUserAsync(); using var driver = person.Client;
        var roles = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!;
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(person.Id, roles.Single(r => r.Name == "Entregador").Id, false, [Unit]))).EnsureSuccessStatusCode();
        var vehicle = await Read<VehicleResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/vehicles", new CreateVehicleRequest("OUTRA MOTO", "CAR2A23", "motorcycle", Unit)));
        var target = await Read<ShiftResponse>(await driver.PostAsJsonAsync(Root + "/shifts", new OpenShiftRequest(Guid.NewGuid(), Unit, vehicle.Id)));
        var request = new ReplenishCargoRequest(Guid.NewGuid(), target.Id, p.Id, 3, 0, "TRANSFERÊNCIA DE UNIDADES", 1, 0);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{source.Id}/cargo/replenishments", request with { EmptyQuantity = 1 })).StatusCode);
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{source.Id}/cargo/replenishments", request)).EnsureSuccessStatusCode();
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{source.Id}/cargo/replenishments", request)).EnsureSuccessStatusCode();
        var cargo = (await driver.GetFromJsonAsync<CargoResponse>(Root + $"/shifts/{target.Id}/cargo"))!;
        Assert.Equal(3, Assert.Single(cargo.Balances).FullQuantity); Assert.Equal("standard", cargo.Balances[0].ProductKind); Assert.Equal(0, cargo.Balances[0].EmptyQuantity);
        var customer = await Customer();
        var order = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(),
            new(Unit, customer.Id, customer.Addresses[0].Id, "phone", "on_delivery", "pix", [new(p.Id, "unit", 4, 0, p.Version)]))));
        order = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + $"/orders/{order.Id}/assign", new AssignOrderRequest(Guid.NewGuid(), target.Id, order.Version)));
        var pending = Assert.Single(order.Assignment!.PendingCargo!); Assert.Equal("standard", pending.ProductKind); Assert.Equal(1, pending.MissingFull); Assert.Equal(0, pending.MissingEmpty);
        var map = (await fixture.OwnerA.GetFromJsonAsync<OperationMapResponse>(Root + $"/operation-map?unitId={Unit}"))!;
        var item = Assert.Single(map.Drivers.Single(d => d.ShiftId == target.Id).Cargo!); Assert.Equal("standard", item.ProductKind); Assert.Equal(3, item.FullQuantity);
    }
}
