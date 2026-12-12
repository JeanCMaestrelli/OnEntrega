using System.Net;
using System.Net.Http.Json;
using Npgsql;
using OnEntrega.Contracts.V1;

namespace OnEntrega.IntegrationTests;

public sealed partial class OrderAssignmentTests : IAsyncLifetime
{
    private readonly AccessFixture fixture = new() { PoolSize = 8 };
    private string Root => $"/api/v1/tenants/{fixture.CompanyA.Id}";
    private Guid Unit => fixture.CompanyA.InitialUnitId;
    public Task InitializeAsync() => fixture.InitializeAsync();
    public Task DisposeAsync() => fixture.DisposeAsync();
    private static async Task<T> Read<T>(HttpResponseMessage reply)
    {
        Assert.True(reply.IsSuccessStatusCode, $"{reply.StatusCode}: {await reply.Content.ReadAsStringAsync()}");
        return (await reply.Content.ReadFromJsonAsync<T>())!;
    }
    private async Task<(ShiftResponse Shift, HttpClient Driver, MemberResponse Member)> Driver(Guid? unit = null, string plate = "ASG1A23")
    {
        var person = await fixture.NewUserAsync();
        var role = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!.Single(r => r.Name == "Entregador");
        var member = await Read<MemberResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(person.Id, role.Id, false, [unit ?? Unit])));
        var vehicle = await Read<VehicleResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/vehicles", new CreateVehicleRequest("MOTO", plate, "motorcycle", unit ?? Unit)));
        var shift = await Read<ShiftResponse>(await person.Client.PostAsJsonAsync(Root + "/shifts", new OpenShiftRequest(Guid.NewGuid(), unit ?? Unit, vehicle.Id)));
        return (shift, person.Client, member);
    }
    private async Task<(ProductResponse Product, OrderDetailsRequest Details)> Catalog()
    {
        var customer = await Read<CustomerResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/customers", new CreateCustomerRequest("CLIENTE", "41999997777",
            [new(null, "CASA", new("01001000", "RUA TESTE", "10", "CENTRO", "CURITIBA", "PR"), true)], true, AllowContainerReturnLater: true)));
        var product = await Read<ProductResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/products", new CreateProductRequest("GAS13", "GAS 13KG", 120m, 300m, 180m)));
        return (product, new(Unit, customer.Id, customer.Addresses[0].Id, "whatsapp", "later", "pix", [new(product.Id, "exchange", 2, 1, product.Version)]));
    }
    private async Task Load(Guid shift, Guid product)
    {
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/inventory/movements", new CreateStockMovementRequest(Guid.NewGuid(), Unit, product, "entry", 20, 10, "INICIAL", 0))).EnsureSuccessStatusCode();
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift}/cargo", new TransferCargoRequest(Guid.NewGuid(), product, "load", 10, 5, "CARGA INICIAL", 0, 1))).EnsureSuccessStatusCode();
    }
    private async Task<OrderResponse> Create(OrderDetailsRequest details) => await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(), details)));
    private string OrderPath(OrderResponse order) => Root + "/orders/" + order.Id;
    private async Task<CargoResponse> Cargo(Guid shift) => (await fixture.OwnerA.GetFromJsonAsync<CargoResponse>(Root + $"/shifts/{shift}/cargo"))!;
    private async Task<ShiftResponse> CurrentShift(Guid id) => (await fixture.OwnerA.GetFromJsonAsync<ShiftResponse[]>(Root + "/shifts?unitId=" + Unit))!.Single(s => s.Id == id);

    [Fact]
    public async Task Assignment_reserves_modes_without_moving_physical_stock_and_unassignment_preserves_history_and_retry()
    {
        var (shift, driver, _) = await Driver(); using var cleanup = driver;
        var (product, details) = await Catalog(); await Load(shift.Id, product.Id);
        var order = await Create(details with { Items = [details.Items[0], new(product.Id, "full_container", 1, 0, product.Version), new(product.Id, "empty_container", 2, 0, product.Version)] });
        var options = (await fixture.OwnerA.GetFromJsonAsync<AssignmentOptionResponse[]>(OrderPath(order) + "/assignment-options"))!;
        Assert.True(Assert.Single(options).CanFulfill);
        var requirement = Assert.Single(options[0].Cargo); Assert.Equal(3, requirement.RequiredFull); Assert.Equal(2, requirement.RequiredEmpty);
        var request = new AssignOrderRequest(Guid.NewGuid(), shift.Id, order.Version);
        var assigned = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/assign", request));
        Assert.Equal("assigned", assigned.Status); Assert.Equal(shift.Id, assigned.Assignment!.ShiftId);
        var replay = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/assign", request)); Assert.Equal(assigned.Version, replay.Version);
        var balance = Assert.Single((await Cargo(shift.Id)).Balances);
        Assert.Equal(10, balance.FullQuantity); Assert.Equal(5, balance.EmptyQuantity); Assert.Equal(3, balance.ReservedFull); Assert.Equal(2, balance.ReservedEmpty);
        var stock = (await fixture.OwnerA.GetFromJsonAsync<StockBalanceResponse>(Root + $"/inventory/balances/{product.Id}?unitId={Unit}"))!;
        Assert.Equal(10, stock.FullQuantity); Assert.Equal(5, stock.EmptyQuantity); Assert.Equal(2, stock.Version);
        var own = (await driver.GetFromJsonAsync<AssignedOrderPage>(Root + $"/shifts/{shift.Id}/orders"))!;
        var visible = Assert.Single(own.Items); Assert.Equal(order.Total, visible.Total); Assert.Equal("10", visible.Address.AddressDetails.Number); Assert.Equal(1, visible.Items[0].CollectNowQuantity); Assert.Equal(1, visible.Items[0].DeferredContainerQuantity);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PutAsJsonAsync(OrderPath(order), new UpdateOrderRequest(Guid.NewGuid(), assigned.Version, details))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/cancel", new CancelOrderRequest(Guid.NewGuid(), assigned.Version, "DESISTIU"))).StatusCode);
        var removal = new UnassignOrderRequest(Guid.NewGuid(), assigned.Version, " Trocar entregador ");
        var pending = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/unassign", removal));
        Assert.Equal("pending", pending.Status); Assert.Null(pending.Assignment);
        (await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/unassign", removal)).EnsureSuccessStatusCode();
        Assert.Equal(0, Assert.Single((await Cargo(shift.Id)).Balances).ReservedFull);
        Assert.Empty((await driver.GetFromJsonAsync<AssignedOrderPage>(Root + $"/shifts/{shift.Id}/orders"))!.Items);
        var events = (await fixture.OwnerA.GetFromJsonAsync<OrderEventPage>(OrderPath(order) + "/events"))!;
        Assert.Equal(3, events.Total); Assert.Equal("TROCAR ENTREGADOR", events.Items[0].Reason); Assert.NotNull(events.Items[1].Snapshot.Assignment); Assert.Null(events.Items[2].Snapshot.Assignment);
        // A historical retry returns its original result without changing the current pending order.
        (await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/assign", request)).EnsureSuccessStatusCode();
        Assert.Equal("pending", (await fixture.OwnerA.GetFromJsonAsync<OrderResponse>(OrderPath(order)))!.Status);
    }

    [Fact]
    public async Task Concurrent_orders_share_physical_cargo_once_and_keep_the_remaining_demand_pending()
    {
        var (shift, driver, _) = await Driver(); using var cleanup = driver;
        var (product, details) = await Catalog(); await Load(shift.Id, product.Id);
        details = details with { Items = [details.Items[0] with { Quantity = 7 }] };
        var a = await Create(details); var b = await Create(details);
        var replies = await Task.WhenAll(fixture.OwnerA.PostAsJsonAsync(OrderPath(a) + "/assign", new AssignOrderRequest(Guid.NewGuid(), shift.Id, 1)), fixture.OwnerA.PostAsJsonAsync(OrderPath(b) + "/assign", new AssignOrderRequest(Guid.NewGuid(), shift.Id, 1)));
        Assert.All(replies, r => Assert.True(r.IsSuccessStatusCode));
        var orders = (await driver.GetFromJsonAsync<AssignedOrderPage>(Root + $"/shifts/{shift.Id}/orders"))!.Items;
        Assert.Equal(2, orders.Length); Assert.Empty(orders[0].Assignment!.PendingCargo!);
        Assert.Equal(4, Assert.Single(orders[1].Assignment!.PendingCargo!).MissingFull);
        var cargo = Assert.Single((await Cargo(shift.Id)).Balances); Assert.Equal(10, cargo.ReservedFull);
        var returned = new TransferCargoRequest(Guid.NewGuid(), product.Id, "return", 1, 0, "RETORNO", cargo.Version, 2);
        var denied = await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/cargo", returned); Assert.Equal(HttpStatusCode.Conflict, denied.StatusCode); Assert.Contains("cargo_reserved", await denied.Content.ReadAsStringAsync());
        var current = await CurrentShift(shift.Id);
        var closing = await Read<ShiftResponse>(await driver.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/close-requests", new RequestShiftCloseRequest(current.Version)));
        denied = await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/confirm-close", new ConfirmShiftCloseRequest(closing.Version, true, null)); Assert.Contains("shift_orders_pending", await denied.Content.ReadAsStringAsync());
        foreach (var order in orders)
            (await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/unassign", new UnassignOrderRequest(Guid.NewGuid(), order.Version, "REPROGRAMADO"))).EnsureSuccessStatusCode();
        Assert.Equal(0, Assert.Single((await Cargo(shift.Id)).Balances).ReservedFull);
    }

    [Fact]
    public async Task Assignment_and_cargo_return_race_keeps_physical_reservations_consistent_and_records_any_shortage()
    {
        var (shift, driver, _) = await Driver(); using var cleanup = driver;
        var (product, details) = await Catalog(); await Load(shift.Id, product.Id);
        var order = await Create(details with { Items = [details.Items[0] with { Quantity = 10 }] });
        var replies = await Task.WhenAll(fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/assign", new AssignOrderRequest(Guid.NewGuid(), shift.Id, 1)),
            fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/cargo", new TransferCargoRequest(Guid.NewGuid(), product.Id, "return", 10, 0, "RETORNO", 1, 2)));
        Assert.True(replies[0].IsSuccessStatusCode);
        Assert.True(replies[1].IsSuccessStatusCode || replies[1].StatusCode == HttpStatusCode.Conflict);
        var balance = Assert.Single((await Cargo(shift.Id)).Balances);
        Assert.True(balance.FullQuantity >= balance.ReservedFull); Assert.True(balance.EmptyQuantity >= balance.ReservedEmpty);
        Assert.True(balance.FullQuantity == 0 || balance.ReservedFull == 10);
        var assigned = (await fixture.OwnerA.GetFromJsonAsync<OrderResponse>(OrderPath(order)))!;
        if (balance.FullQuantity == 0) Assert.Equal(10, Assert.Single(assigned.Assignment!.PendingCargo!).MissingFull);
        else Assert.Empty(assigned.Assignment!.PendingCargo!);
    }

    [Fact]
    public async Task Missing_full_and_empty_cargo_is_visible_without_a_balance_and_resolves_in_assignment_order()
    {
        var (shift, driver, _) = await Driver(); using var cleanup = driver;
        var (product, details) = await Catalog();
        details = details with { Items = [details.Items[0] with { Quantity = 5 }, new(product.Id, "empty_container", 2, 0, product.Version)] };
        var first = await Create(details); var second = await Create(details);
        var operation = new AssignOrderRequest(Guid.NewGuid(), shift.Id, 1);
        first = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(OrderPath(first) + "/assign", operation));
        second = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(OrderPath(second) + "/assign", new AssignOrderRequest(Guid.NewGuid(), shift.Id, 1)));
        var missing = Assert.Single(first.Assignment!.PendingCargo!); Assert.Equal(5, missing.MissingFull); Assert.Equal(2, missing.MissingEmpty);
        Assert.Equal(0, missing.InPossessionFull); Assert.Equal(0, missing.InPossessionEmpty);
        Assert.Empty((await Cargo(shift.Id)).Balances);
        var summary = (await fixture.OwnerA.GetFromJsonAsync<OrderPage>(Root + $"/orders?unitId={Unit}&status=assigned"))!;
        Assert.All(summary.Items, o => Assert.Equal(5, Assert.Single(o.Assignment!.PendingCargo!).MissingFull));
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.GetAsync($"/api/v1/tenants/{fixture.CompanyB.Id}/orders/{first.Id}")).StatusCode);
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/inventory/movements", new CreateStockMovementRequest(Guid.NewGuid(), Unit, product.Id, "entry", 10, 4, "INICIAL", 0))).EnsureSuccessStatusCode();
        // A partial load must work even while total assigned demand exceeds cargo.
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/cargo", new TransferCargoRequest(Guid.NewGuid(), product.Id, "load", 3, 1, "REPOSICAO PARCIAL", 0, 1))).EnsureSuccessStatusCode();
        var queue = (await driver.GetFromJsonAsync<AssignedOrderPage>(Root + $"/shifts/{shift.Id}/orders?page=1"))!;
        missing = Assert.Single(queue.Items[0].Assignment!.PendingCargo!); Assert.Equal(2, missing.MissingFull); Assert.Equal(1, missing.MissingEmpty);
        Assert.Equal(3, missing.InPossessionFull); Assert.Equal(1, missing.InPossessionEmpty);
        missing = Assert.Single(queue.Items[1].Assignment!.PendingCargo!); Assert.Equal(5, missing.MissingFull); Assert.Equal(2, missing.MissingEmpty);
        Assert.Equal(3, missing.InPossessionFull); Assert.Equal(1, missing.InPossessionEmpty);
        var current = (await fixture.OwnerA.GetFromJsonAsync<OrderResponse>(OrderPath(second)))!;
        var currentCargo = Assert.Single(Assert.Single(current.Dispatches!).Assignment.PendingCargo!);
        Assert.Equal(3, currentCargo.InPossessionFull); Assert.Equal(1, currentCargo.InPossessionEmpty);
        var cargo = Assert.Single((await Cargo(shift.Id)).Balances); Assert.Equal(3, cargo.ReservedFull); Assert.Equal(1, cargo.ReservedEmpty);
        var optionsOrder = await Create(details);
        var option = Assert.Single((await fixture.OwnerA.GetFromJsonAsync<AssignmentOptionResponse[]>(OrderPath(optionsOrder) + "/assignment-options"))!);
        Assert.False(option.CanFulfill); Assert.Equal(0, Assert.Single(option.Cargo).AvailableFull); Assert.Equal(0, option.Cargo[0].AvailableEmpty);
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/cargo", new TransferCargoRequest(Guid.NewGuid(), product.Id, "load", 4, 2, "REPOSICAO", 1, 2))).EnsureSuccessStatusCode();
        queue = (await driver.GetFromJsonAsync<AssignedOrderPage>(Root + $"/shifts/{shift.Id}/orders"))!;
        Assert.Empty(queue.Items[0].Assignment!.PendingCargo!);
        missing = Assert.Single(queue.Items[1].Assignment!.PendingCargo!); Assert.Equal(3, missing.MissingFull); Assert.Equal(1, missing.MissingEmpty);
        Assert.Equal(7, missing.InPossessionFull); Assert.Equal(3, missing.InPossessionEmpty);
        // Removing an earlier order releases its allocation for the next one, without moving stock.
        (await fixture.OwnerA.PostAsJsonAsync(OrderPath(first) + "/unassign", new UnassignOrderRequest(Guid.NewGuid(), first.Version, "REPROGRAMAR"))).EnsureSuccessStatusCode();
        Assert.Empty((await fixture.OwnerA.GetFromJsonAsync<OrderResponse>(OrderPath(second)))!.Assignment!.PendingCargo!);
        var historical = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(OrderPath(first) + "/assign", operation));
        Assert.Equal(5, Assert.Single(historical.Assignment!.PendingCargo!).MissingFull);
        var events = (await fixture.OwnerA.GetFromJsonAsync<OrderEventPage>(OrderPath(first) + "/events"))!;
        Assert.Equal(2, Assert.Single(events.Items, e => e.Kind == "assigned").Snapshot.Assignment!.PendingCargo![0].MissingEmpty);
        Assert.Equal(7, Assert.Single((await Cargo(shift.Id)).Balances).FullQuantity);
    }

    [Fact]
    public async Task One_order_can_be_split_between_trips_and_drivers_without_duplicating_quantities_or_container_collection()
    {
        var (firstShift, firstDriver, _) = await Driver(); using var cleanupFirst = firstDriver;
        var (secondShift, secondDriver, _) = await Driver(plate: "PAR2A23"); using var cleanupSecond = secondDriver;
        var (product, details) = await Catalog();
        details = details with { Items = [details.Items[0] with { Quantity = 5, DeferredContainerQuantity = 2 }] };
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/inventory/movements", new CreateStockMovementRequest(Guid.NewGuid(), Unit, product.Id, "entry", 10, 0, "INICIAL", 0))).EnsureSuccessStatusCode();
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{firstShift.Id}/cargo", new TransferCargoRequest(Guid.NewGuid(), product.Id, "load", 2, 0, "PRIMEIRA VIAGEM", 0, 1))).EnsureSuccessStatusCode();
        var order = await Create(details); var line = order.Items[0];
        var firstRequest = new AssignOrderRequest(Guid.NewGuid(), firstShift.Id, order.Version, [new(line.Id, 2)]);
        order = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/assign", firstRequest));
        var firstDispatch = Assert.Single(order.Dispatches!);
        Assert.Equal(3, Assert.Single(order.UnassignedItems!).Quantity); Assert.Empty(firstDispatch.Assignment.PendingCargo!);
        var invalid = await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/assign", new AssignOrderRequest(Guid.NewGuid(), secondShift.Id, order.Version, [new(line.Id, 4)]));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        invalid = await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/assign", new AssignOrderRequest(Guid.NewGuid(), secondShift.Id, order.Version, [new(Guid.NewGuid(), 1)]));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        order = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/assign", new AssignOrderRequest(Guid.NewGuid(), firstShift.Id, order.Version, [new(line.Id, 1)])));
        var secondDispatch = order.Dispatches![1]; Assert.Equal(1, Assert.Single(secondDispatch.Assignment.PendingCargo!).MissingFull);
        order = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/assign", new AssignOrderRequest(Guid.NewGuid(), secondShift.Id, order.Version, [new(line.Id, 2)])));
        Assert.Equal(3, order.Dispatches!.Length); Assert.Empty(order.UnassignedItems!); Assert.Equal(600m, order.Total);
        var dispatchedItems = order.Dispatches.SelectMany(d => d.Items).ToArray();
        Assert.Equal(5, dispatchedItems.Sum(i => i.Quantity)); Assert.Equal(3, dispatchedItems.Sum(i => i.CollectNowQuantity)); Assert.Equal(2, dispatchedItems.Sum(i => i.DeferredContainerQuantity));
        var firstQueue = (await firstDriver.GetFromJsonAsync<AssignedOrderPage>(Root + $"/shifts/{firstShift.Id}/orders"))!;
        var secondQueue = (await secondDriver.GetFromJsonAsync<AssignedOrderPage>(Root + $"/shifts/{secondShift.Id}/orders"))!;
        Assert.Equal(2, firstQueue.Total); Assert.Single(secondQueue.Items);
        Assert.Equal(3, firstQueue.Items.Sum(o => Assert.Single(o.Items).Quantity));
        Assert.All(firstQueue.Items, o => { Assert.Single(o.Dispatches!); Assert.Empty(o.UnassignedItems!); Assert.Equal(firstShift.Id, o.Assignment!.ShiftId); });
        Assert.Equal(2, Assert.Single(secondQueue.Items[0].Items).DeferredContainerQuantity);
        Assert.Equal(2, Assert.Single(secondQueue.Items[0].Assignment!.PendingCargo!).MissingFull);
        var summary = Assert.Single((await fixture.OwnerA.GetFromJsonAsync<OrderPage>(Root + $"/orders?unitId={Unit}&status=assigned"))!.Items);
        Assert.Equal(3, summary.Dispatches!.Length); Assert.Equal(0, summary.UnassignedQuantity); Assert.Equal(3, Assert.Single(summary.Assignment!.PendingCargo!).MissingFull);
        var secondClosing = await Read<ShiftResponse>(await secondDriver.PostAsJsonAsync(Root + $"/shifts/{secondShift.Id}/close-requests", new RequestShiftCloseRequest((await CurrentShift(secondShift.Id)).Version)));
        var denied = await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{secondShift.Id}/confirm-close", new ConfirmShiftCloseRequest(secondClosing.Version, true, null));
        Assert.Contains("shift_orders_pending", await denied.Content.ReadAsStringAsync());
        order = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/unassign", new UnassignOrderRequest(Guid.NewGuid(), order.Version, "REPROGRAMAR UMA VIAGEM", secondDispatch.Id)));
        Assert.Equal("assigned", order.Status); Assert.Equal(1, Assert.Single(order.UnassignedItems!).Quantity); Assert.Equal(2, order.Dispatches!.Length);
        Assert.Single((await firstDriver.GetFromJsonAsync<AssignedOrderPage>(Root + $"/shifts/{firstShift.Id}/orders"))!.Items);
        Assert.Single((await secondDriver.GetFromJsonAsync<AssignedOrderPage>(Root + $"/shifts/{secondShift.Id}/orders"))!.Items);
        var replay = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/assign", firstRequest));
        Assert.Single(replay.Dispatches!); Assert.Equal(3, replay.UnassignedItems![0].Quantity);
        order = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/unassign", new UnassignOrderRequest(Guid.NewGuid(), order.Version, "REPROGRAMAR TODAS")));
        Assert.Equal("pending", order.Status); Assert.Empty(order.Dispatches!);
        var updated = await Read<OrderResponse>(await fixture.OwnerA.PutAsJsonAsync(OrderPath(order), new UpdateOrderRequest(Guid.NewGuid(), order.Version, details)));
        Assert.Equal(5, Assert.Single(updated.Items).Quantity);
    }

    [Fact]
    public async Task Concurrent_assignments_of_one_order_have_one_winner_and_retries_cannot_change_the_driver()
    {
        var (shift, driver, _) = await Driver(); using var cleanup = driver;
        var (other, otherDriver, _) = await Driver(plate: "ASG2A23"); using var cleanupOther = otherDriver;
        var (product, details) = await Catalog(); await Load(shift.Id, product.Id);
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{other.Id}/cargo", new TransferCargoRequest(Guid.NewGuid(), product.Id, "load", 10, 0, "SEGUNDA CARGA", 0, 2))).EnsureSuccessStatusCode();
        var order = await Create(details); var operation = Guid.NewGuid();
        var replies = await Task.WhenAll(fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/assign", new AssignOrderRequest(operation, shift.Id, 1)), fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/assign", new AssignOrderRequest(Guid.NewGuid(), other.Id, 1)));
        Assert.Single(replies, r => r.IsSuccessStatusCode); Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(2, (await fixture.OwnerA.GetFromJsonAsync<OrderEventPage>(OrderPath(order) + "/events"))!.Total);
        var assigned = (await fixture.OwnerA.GetFromJsonAsync<OrderResponse>(OrderPath(order)))!;
        Assert.Equal(2, Assert.Single((await Cargo(assigned.Assignment!.ShiftId)).Balances).ReservedFull);
        Assert.Empty((await (assigned.Assignment.ShiftId == shift.Id ? otherDriver : driver).GetFromJsonAsync<AssignedOrderPage>(Root + $"/shifts/{(assigned.Assignment.ShiftId == shift.Id ? other.Id : shift.Id)}/orders"))!.Items);
    }

    [Fact]
    public async Task Scope_is_limited_to_company_branch_own_driver_and_active_membership_but_central_can_recover_revoked_assignments()
    {
        var (shift, driver, member) = await Driver(); using var cleanup = driver;
        var (product, details) = await Catalog(); await Load(shift.Id, product.Id); var order = await Create(details);
        var otherUnit = await Read<UnitResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("OUTRA", "RUA OUTRA")));
        var (foreignShift, foreignDriver, _) = await Driver(otherUnit.Id, "ASG3A23"); using var cleanupForeign = foreignDriver;
        Assert.DoesNotContain((await fixture.OwnerA.GetFromJsonAsync<AssignmentOptionResponse[]>(OrderPath(order) + "/assignment-options"))!, s => s.ShiftId == foreignShift.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/assign", new AssignOrderRequest(Guid.NewGuid(), foreignShift.Id, 1))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await driver.PostAsJsonAsync(OrderPath(order) + "/assign", new AssignOrderRequest(Guid.NewGuid(), shift.Id, 1))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.GetAsync($"/api/v1/tenants/{fixture.CompanyB.Id}/shifts/{shift.Id}/orders")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await foreignDriver.GetAsync(Root + $"/shifts/{shift.Id}/orders")).StatusCode);
        var assigned = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/assign", new AssignOrderRequest(Guid.NewGuid(), shift.Id, 1)));
        Assert.Equal(HttpStatusCode.Forbidden, (await driver.GetAsync(OrderPath(order))).StatusCode);
        (await fixture.OwnerA.DeleteAsync(Root + "/members/" + member.Id)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await driver.GetAsync(Root + $"/shifts/{shift.Id}/orders")).StatusCode);
        (await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/unassign", new UnassignOrderRequest(Guid.NewGuid(), assigned.Version, "ACESSO REVOGADO"))).EnsureSuccessStatusCode();
        Assert.DoesNotContain((await fixture.OwnerA.GetFromJsonAsync<AssignmentOptionResponse[]>(OrderPath(order) + "/assignment-options"))!, s => s.ShiftId == shift.Id);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/assign", new AssignOrderRequest(Guid.NewGuid(), shift.Id, 3))).StatusCode);
    }

    [Fact]
    public async Task Composite_foreign_key_rejects_assignment_to_another_branch_and_rls_hides_order()
    {
        var (shift, driver, _) = await Driver(); using var cleanup = driver;
        var (product, details) = await Catalog(); await Load(shift.Id, product.Id); var order = await Create(details);
        var otherUnit = await Read<UnitResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("OUTRA", "RUA OUTRA")));
        var (otherShift, otherDriver, _) = await Driver(otherUnit.Id, "ASG4A23"); using var cleanupOther = otherDriver;
        (await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/assign", new AssignOrderRequest(Guid.NewGuid(), shift.Id, 1))).EnsureSuccessStatusCode();
        var pending = await Create(details);
        await using var connection = new NpgsqlConnection(fixture.RuntimeConnection); await connection.OpenAsync();
        Assert.Equal(0L, await new NpgsqlCommand("SELECT count(*) FROM orders", connection).ExecuteScalarAsync());
        Assert.Equal(0L, await new NpgsqlCommand("SELECT count(*) FROM order_dispatches", connection).ExecuteScalarAsync());
        Assert.Equal(0L, await new NpgsqlCommand("SELECT count(*) FROM order_dispatch_items", connection).ExecuteScalarAsync());
        await using var tx = await connection.BeginTransactionAsync();
        await using var select = new NpgsqlCommand("SELECT set_config('app.tenant_id', @t, true)", connection, tx); select.Parameters.AddWithValue("t", fixture.CompanyA.Id.ToString()); await select.ExecuteNonQueryAsync();
        await using var invalid = new NpgsqlCommand("""
            UPDATE orders target SET status = 'assigned', version = target.version + 1,
                assigned_shift_id = @s, assigned_by_membership_id = source.assigned_by_membership_id,
                assigned_at = source.assigned_at, assigned_driver_name = source.assigned_driver_name,
                assigned_vehicle_name = source.assigned_vehicle_name, assigned_vehicle_plate = source.assigned_vehicle_plate
            FROM orders source WHERE target.id = @o AND source.id = @source
            """, connection, tx);
        invalid.Parameters.AddWithValue("s", otherShift.Id); invalid.Parameters.AddWithValue("o", pending.Id); invalid.Parameters.AddWithValue("source", order.Id);
        var ex = await Assert.ThrowsAsync<PostgresException>(() => invalid.ExecuteNonQueryAsync()); Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, ex.SqlState);
    }
}
