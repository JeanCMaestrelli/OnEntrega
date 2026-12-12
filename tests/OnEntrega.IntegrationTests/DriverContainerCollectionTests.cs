using System.Net;
using System.Net.Http.Json;
using OnEntrega.Contracts.V1;

namespace OnEntrega.IntegrationTests;

public sealed partial class OrderAssignmentTests
{
    [Fact]
    public async Task Driver_collects_only_own_customer_unit_product_debts_into_cargo_and_replays_atomically()
    {
        var (shift, driver, _) = await Driver(); using var cleanup = driver;
        var (product, details) = await Catalog(); await Load(shift.Id, product.Id);
        var customerPath = Root + $"/customers/{details.CustomerId}/containers";
        await Read<ContainerEntryResponse>(await fixture.OwnerA.PostAsJsonAsync(customerPath,
            new CreateContainerDebtRequest(Guid.NewGuid(), Unit, product.Id, 2, "PENDENCIA ANTIGA")));
        await Read<ContainerEntryResponse>(await fixture.OwnerA.PostAsJsonAsync(customerPath,
            new CreateContainerDebtRequest(Guid.NewGuid(), Unit, product.Id, 1, "OUTRA PENDENCIA")));
        var otherUnit = await Read<UnitResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("OUTRA FILIAL", "OUTRA RUA, 10")));
        await Read<ContainerEntryResponse>(await fixture.OwnerA.PostAsJsonAsync(customerPath,
            new CreateContainerDebtRequest(Guid.NewGuid(), otherUnit.Id, product.Id, 10, "PENDENCIA OUTRA FILIAL")));
        var order = await AssignTrip(await Create(details), shift.Id); var trip = order.Dispatches!.Single();
        await StartTrip(driver, order, trip.Id);
        var page = (await driver.GetFromJsonAsync<AssignedOrderPage>(Root + $"/shifts/{shift.Id}/orders?status=active"))!;
        Assert.Equal(3, Assert.Single(Assert.Single(page.Items).ContainerReturnBalances!).PendingQuantity);
        var request = new CompleteDeliveryRequest(Guid.NewGuid(), 2, DateTimeOffset.UtcNow, [new(trip.Items[0].Id, 1, 1)], 120m, "pix", [new(product.Id, 4)]);
        Assert.Equal(HttpStatusCode.Conflict, (await driver.PostAsJsonAsync(DeliveryPath(order, trip.Id) + "/complete", request)).StatusCode);
        Assert.Equal(10, Assert.Single((await Cargo(shift.Id)).Balances).FullQuantity);
        request = request with { ContainerReturns = [new(product.Id, 3)] };
        var receipt = await Read<DeliveryReceiptResponse>(await driver.PostAsJsonAsync(DeliveryPath(order, trip.Id) + "/complete", request));
        Assert.Equal(3, Assert.Single(receipt.ContainerReturns!).Quantity);
        await Read<DeliveryReceiptResponse>(await driver.PostAsJsonAsync(DeliveryPath(order, trip.Id) + "/complete", request));
        var cargo = Assert.Single((await Cargo(shift.Id)).Balances);
        Assert.Equal(9, cargo.FullQuantity); Assert.Equal(9, cargo.EmptyQuantity);
        var stock = (await fixture.OwnerA.GetFromJsonAsync<StockBalanceResponse>(Root + $"/inventory/balances/{product.Id}?unitId={Unit}"))!;
        Assert.Equal(5, stock.EmptyQuantity);
        var debts = (await fixture.OwnerA.GetFromJsonAsync<ContainerDebtPage>(customerPath + "?unitId=" + Unit))!;
        Assert.Equal(0, debts.Items.Sum(d => d.PendingQuantity));
        var foreignDebt = (await fixture.OwnerA.GetFromJsonAsync<ContainerDebtPage>(customerPath + "?unitId=" + otherUnit.Id))!;
        Assert.Equal(10, Assert.Single(foreignDebt.Items).PendingQuantity);
        var current = (await fixture.OwnerA.GetFromJsonAsync<OrderResponse>(OrderPath(order)))!;
        Assert.Equal(3, Assert.Single(current.Dispatches!.Single(d => d.Id == trip.Id).ContainerReturns!).Quantity);
        page = (await driver.GetFromJsonAsync<AssignedOrderPage>(Root + $"/shifts/{shift.Id}/orders?status=active"))!;
        Assert.Empty(Assert.Single(page.Items).ContainerReturnBalances!);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.GetAsync(Root + $"/shifts/{shift.Id}/orders")).StatusCode);
    }

    [Fact]
    public async Task Selling_an_empty_and_collecting_an_old_empty_preserves_the_net_movement_and_settles_the_debt()
    {
        var (shift, driver, _) = await Driver(); using var cleanup = driver;
        var (product, details) = await Catalog(); await Load(shift.Id, product.Id);
        var customerPath = Root + $"/customers/{details.CustomerId}/containers";
        await Read<ContainerEntryResponse>(await fixture.OwnerA.PostAsJsonAsync(customerPath,
            new CreateContainerDebtRequest(Guid.NewGuid(), Unit, product.Id, 1, "RECIPIENTE ANTIGO")));
        var order = await AssignTrip(await Create(details with { Items = [new(product.Id, "empty_container", 1, 0, product.Version)] }), shift.Id);
        var trip = order.Dispatches!.Single(); await StartTrip(driver, order, trip.Id);
        var receipt = await Read<DeliveryReceiptResponse>(await driver.PostAsJsonAsync(DeliveryPath(order, trip.Id) + "/complete",
            new CompleteDeliveryRequest(Guid.NewGuid(), 2, DateTimeOffset.UtcNow, [new(trip.Items[0].Id, 1, 0)], 0m, "unspecified", [new(product.Id, 1)])));
        Assert.Equal(1, Assert.Single(receipt.ContainerReturns!).Quantity);
        var cargo = await Cargo(shift.Id);
        Assert.Equal(5, Assert.Single(cargo.Balances).EmptyQuantity);
        var movement = Assert.Single(cargo.Movements, m => m.Kind == "delivery");
        Assert.Equal(0, movement.EmptyDelta); Assert.Equal(0, movement.FullDelta);
        Assert.Equal(0, Assert.Single((await fixture.OwnerA.GetFromJsonAsync<ContainerDebtPage>(customerPath + "?unitId=" + Unit))!.Items).PendingQuantity);
    }

    [Fact]
    public async Task Pickup_and_return_at_base_cannot_settle_the_same_debt_twice()
    {
        var (shift, driver, _) = await Driver(); using var cleanup = driver;
        var (product, details) = await Catalog(); await Load(shift.Id, product.Id);
        var customerPath = Root + $"/customers/{details.CustomerId}/containers";
        await Read<ContainerEntryResponse>(await fixture.OwnerA.PostAsJsonAsync(customerPath,
            new CreateContainerDebtRequest(Guid.NewGuid(), Unit, product.Id, 1, "PENDENCIA PARA COLETAR")));
        var debt = Assert.Single((await fixture.OwnerA.GetFromJsonAsync<ContainerDebtPage>(customerPath + "?unitId=" + Unit))!.Items);
        var order = await AssignTrip(await Create(details), shift.Id); var trip = order.Dispatches!.Single();
        await StartTrip(driver, order, trip.Id);
        var confirmation = new CompleteDeliveryRequest(Guid.NewGuid(), 2, DateTimeOffset.UtcNow, [new(trip.Items[0].Id, 1, 1)], 120m, "pix", [new(product.Id, 1)]);
        var results = await Task.WhenAll(driver.PostAsJsonAsync(DeliveryPath(order, trip.Id) + "/complete", confirmation),
            fixture.OwnerA.PostAsJsonAsync(customerPath + $"/{debt.Id}/returns", new ReturnContainersRequest(Guid.NewGuid(), 1, "DEVOLVIDO NA BASE", debt.Version)));
        Assert.Single(results, r => r.IsSuccessStatusCode);
        var rejected = Assert.Single(results, r => !r.IsSuccessStatusCode);
        Assert.True(rejected.StatusCode == HttpStatusCode.Conflict, await rejected.Content.ReadAsStringAsync());
        var debts = (await fixture.OwnerA.GetFromJsonAsync<ContainerDebtPage>(customerPath + "?unitId=" + Unit))!;
        Assert.Equal(0, Assert.Single(debts.Items).PendingQuantity);
        var cargo = Assert.Single((await Cargo(shift.Id)).Balances);
        var stock = (await fixture.OwnerA.GetFromJsonAsync<StockBalanceResponse>(Root + $"/inventory/balances/{product.Id}?unitId={Unit}"))!;
        Assert.Equal(results[0].IsSuccessStatusCode ? 7 : 5, cargo.EmptyQuantity);
        Assert.Equal(results[0].IsSuccessStatusCode ? 5 : 6, stock.EmptyQuantity);
    }
}
