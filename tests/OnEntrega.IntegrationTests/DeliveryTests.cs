using System.Net;
using System.Net.Http.Json;
using Npgsql;
using OnEntrega.Contracts.V1;

namespace OnEntrega.IntegrationTests;

public sealed partial class OrderAssignmentTests
{
    [Fact]
    public async Task Authorized_doorstep_changes_create_debts_even_when_the_plan_requires_payment_and_all_empties()
    {
        var (shift, driver, _) = await Driver(); using var cleanup = driver;
        var (product, details) = await Catalog(); await Load(shift.Id, product.Id);
        details = details with { PaymentTiming = "on_delivery", PaymentMethod = "unspecified", Items = [details.Items[0] with { Quantity = 3, DeferredContainerQuantity = 0 }] };
        var order = await AssignTrip(await Create(details), shift.Id); var trip = order.Dispatches!.Single();
        Assert.True(order.AllowPayLaterSnapshot); Assert.True(order.AllowContainerReturnLaterSnapshot);
        await StartTrip(driver, order, trip.Id);
        var request = new CompleteDeliveryRequest(Guid.NewGuid(), 2, DateTimeOffset.UtcNow, [new(trip.Items[0].Id, 1, 0)], 0, "unspecified");
        var partial = await Read<DeliveryReceiptResponse>(await driver.PostAsJsonAsync(DeliveryPath(order,trip.Id)+"/complete",request));
        await Read<DeliveryReceiptResponse>(await driver.PostAsJsonAsync(DeliveryPath(order,trip.Id)+"/complete",request));
        Assert.Equal(120m, partial.DeliveredAmount); Assert.Equal(0m, partial.PaidAmount);
        var next = Assert.IsType<OrderDispatchResponse>(partial.NextTrip);
        Assert.Equal(2, next.Items.Single().Quantity); Assert.Equal(0, next.Items.Single().DeferredContainerQuantity);
        var (otherShift, otherDriver, _) = await Driver(plate: "FLX1A23"); using var otherCleanup = otherDriver;
        (await fixture.OwnerA.PostAsJsonAsync(Root+$"/shifts/{otherShift.Id}/cargo", new TransferCargoRequest(Guid.NewGuid(),product.Id,"load",2,0,"CARGA CONTINUACAO",0,2))).EnsureSuccessStatusCode();
        order = (await fixture.OwnerA.GetFromJsonAsync<OrderResponse>(OrderPath(order)))!;
        order = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(OrderPath(order)+"/unassign",new UnassignOrderRequest(Guid.NewGuid(),order.Version,"OUTRO ENTREGADOR",next.Id)));
        order = await AssignTrip(order, otherShift.Id); next = order.Dispatches!.Single(d => d.Status == "assigned");
        await StartTrip(otherDriver, order, next.Id);
        await Read<DeliveryReceiptResponse>(await otherDriver.PostAsJsonAsync(DeliveryPath(order,next.Id)+"/complete",new CompleteDeliveryRequest(Guid.NewGuid(),2,DateTimeOffset.UtcNow,[new(next.Items[0].Id,2,0)],0,"unspecified")));
        order = (await fixture.OwnerA.GetFromJsonAsync<OrderResponse>(OrderPath(order)))!;
        Assert.Equal("delivered", order.Status); Assert.Equal(360m, order.DeliveredAmount); Assert.Equal(0m, order.PaidAmount);
        Assert.Equal(0, order.Items.Single().DeferredContainerQuantity);
        Assert.All(order.Dispatches!, d => Assert.Equal(0, d.Items.Single().DeferredContainerQuantity));
        var debts = (await fixture.OwnerA.GetFromJsonAsync<ContainerDebtPage>(Root+$"/customers/{details.CustomerId}/containers?unitId={Unit}"))!;
        Assert.Equal(2, debts.Items.Length); Assert.Equal(3, debts.Items.Sum(d => d.PendingQuantity));
        Assert.Equal(5, (await Cargo(shift.Id)).Balances.Single().EmptyQuantity);
        Assert.Equal(0, (await Cargo(otherShift.Id)).Balances.Single().EmptyQuantity);
    }
    private string DeliveryPath(OrderResponse o, Guid d) => OrderPath(o) + $"/dispatches/{d}";
    private async Task<OrderResponse> AssignTrip(OrderResponse order, Guid shift) => await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(OrderPath(order)+"/assign", new AssignOrderRequest(Guid.NewGuid(),shift,order.Version)));
    private async Task<DeliveryReceiptResponse> StartTrip(HttpClient driver, OrderResponse order, Guid trip, long version=1) =>
        await Read<DeliveryReceiptResponse>(await driver.PostAsJsonAsync(DeliveryPath(order,trip)+"/start",new StartDeliveryRequest(Guid.NewGuid(),version,DateTimeOffset.UtcNow)));

    [Fact]
    public async Task Delivery_atomically_consumes_cargo_records_empties_credit_debt_and_replays_without_duplicates()
    {
        var (shift,driver,_) = await Driver(); using var cleanup=driver;
        var (product,details)=await Catalog(); await Load(shift.Id,product.Id);
        details=details with { Items=[details.Items[0],new(product.Id,"full_container",1,0,product.Version),new(product.Id,"empty_container",2,0,product.Version)] };
        var order=await AssignTrip(await Create(details),shift.Id); var trip=order.Dispatches!.Single();
        var started=await StartTrip(driver,order,trip.Id); Assert.Equal("in_delivery",started.Status);
        var request=new CompleteDeliveryRequest(Guid.NewGuid(),started.Version,DateTimeOffset.UtcNow,
            trip.Items.Select(i=>new DeliveryItemRequest(i.Id,i.Quantity,i.CollectNowQuantity)).ToArray(),150m,"cash");
        var receipt=await Read<DeliveryReceiptResponse>(await driver.PostAsJsonAsync(DeliveryPath(order,trip.Id)+"/complete",request));
        Assert.Equal("delivered",receipt.Status); Assert.Equal(900m,receipt.DeliveredAmount); Assert.Equal(150m,receipt.PaidAmount);
        await Read<DeliveryReceiptResponse>(await driver.PostAsJsonAsync(DeliveryPath(order,trip.Id)+"/complete",request));
        var current=(await fixture.OwnerA.GetFromJsonAsync<OrderResponse>(OrderPath(order)))!;
        Assert.Equal("delivered",current.Status); Assert.Equal(900m,current.DeliveredAmount); Assert.Equal(150m,current.PaidAmount); Assert.Empty(current.UnassignedItems!);
        var cargo=await Cargo(shift.Id); Assert.Equal(7,cargo.Balances.Single().FullQuantity); Assert.Equal(4,cargo.Balances.Single().EmptyQuantity);
        Assert.Single(cargo.Movements,m=>m.Kind=="delivery"); Assert.Equal(0,cargo.Balances.Single().ReservedFull);
        var debts=(await fixture.OwnerA.GetFromJsonAsync<ContainerDebtPage>(Root+$"/customers/{details.CustomerId}/containers?unitId={Unit}"))!;
        Assert.Equal(1,debts.Items.Single().PendingQuantity);
        var stock=(await fixture.OwnerA.GetFromJsonAsync<StockBalanceResponse>(Root+$"/inventory/balances/{product.Id}?unitId={Unit}"))!;
        Assert.Equal(10,stock.FullQuantity); Assert.Equal(5,stock.EmptyQuantity);
        Assert.Equal(HttpStatusCode.Conflict,(await driver.PostAsJsonAsync(DeliveryPath(order,trip.Id)+"/complete",request with { PaidAmount=151m })).StatusCode);
    }

    [Fact]
    public async Task Partial_delivery_releases_only_undelivered_items_for_another_driver_and_finalizes_after_all_items()
    {
        var (first,a,_)=await Driver(); using var ca=a;
        var (second,b,_)=await Driver(plate:"ASG2A23"); using var cb=b;
        var (product,details)=await Catalog(); await Load(first.Id,product.Id);
        (await fixture.OwnerA.PostAsJsonAsync(Root+$"/shifts/{second.Id}/cargo",new TransferCargoRequest(Guid.NewGuid(),product.Id,"load",5,0,"CARGA SEGUNDA",0,2))).EnsureSuccessStatusCode();
        var order=await AssignTrip(await Create(details with { Items=[details.Items[0] with { Quantity=3 }] }),first.Id);
        var trip=order.Dispatches!.Single(); await StartTrip(a,order,trip.Id);
        var partial = await Read<DeliveryReceiptResponse>(await a.PostAsJsonAsync(DeliveryPath(order,trip.Id)+"/complete",new CompleteDeliveryRequest(Guid.NewGuid(),2,DateTimeOffset.UtcNow,[new(trip.Items[0].Id,1,1)],120m,"pix")));
        order=(await fixture.OwnerA.GetFromJsonAsync<OrderResponse>(OrderPath(order)))!;
        Assert.Equal("in_delivery",order.Status); Assert.Empty(order.UnassignedItems!);
        var continuation = Assert.IsType<OrderDispatchResponse>(partial.NextTrip);
        Assert.Equal(2, continuation.Items.Single().Quantity);
        order = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(OrderPath(order)+"/unassign", new UnassignOrderRequest(Guid.NewGuid(),order.Version,"OUTRO ENTREGADOR",continuation.Id)));
        Assert.Equal(2,order.UnassignedItems!.Single().Quantity);
        order=await AssignTrip(order,second.Id); var next=order.Dispatches!.Single(d=>d.Status=="assigned");
        Assert.Equal(2,next.Items.Single().Quantity); Assert.Equal(1,next.Items.Single().DeferredContainerQuantity);
        var secondQueue = (await b.GetFromJsonAsync<AssignedOrderPage>(Root+$"/shifts/{second.Id}/orders"))!;
        var secondProgress = Assert.IsType<OrderDeliveryProgressResponse>(secondQueue.Items.Single().DeliveryProgress);
        Assert.Equal(3, secondProgress.OrderedQuantity); Assert.Equal(1, secondProgress.DeliveredQuantity); Assert.Equal(2, secondProgress.PendingQuantity);
        Assert.Equal(2, secondProgress.PendingItems.Single().Quantity);
        Assert.Single(secondQueue.Items.Single().Dispatches!); // Never expose the other driver's trip.
        Assert.Equal(HttpStatusCode.NotFound,(await a.PostAsJsonAsync(DeliveryPath(order,next.Id)+"/start",new StartDeliveryRequest(Guid.NewGuid(),1,DateTimeOffset.UtcNow))).StatusCode);
        await StartTrip(b,order,next.Id);
        await Read<DeliveryReceiptResponse>(await b.PostAsJsonAsync(DeliveryPath(order,next.Id)+"/complete",new CompleteDeliveryRequest(Guid.NewGuid(),2,DateTimeOffset.UtcNow,[new(next.Items[0].Id,2,1)],240m,"card")));
        order=(await fixture.OwnerA.GetFromJsonAsync<OrderResponse>(OrderPath(order)))!;
        Assert.Equal("delivered",order.Status); Assert.Equal(360m,order.PaidAmount); Assert.Empty(order.UnassignedItems!);
        var own=(await a.GetFromJsonAsync<AssignedOrderPage>(Root+$"/shifts/{first.Id}/orders"))!;
        Assert.Equal(3, own.Items.Single().DeliveryProgress!.DeliveredQuantity); Assert.Empty(own.Items.Single().DeliveryProgress!.PendingItems);
        Assert.Single(own.Items); Assert.Single(own.Items[0].Dispatches!); Assert.Equal(3,own.Items[0].Items.Single().Quantity); Assert.Equal(1,own.Items[0].Dispatches![0].Outcome!.Single().DeliveredQuantity);
    }

    [Fact]
    public async Task Start_accepts_pending_cargo_but_confirmation_requires_own_driver_version_and_actual_reserved_quantities()
    {
        var (shift,driver,_)=await Driver(); using var cleanup=driver;
        var (product,details)=await Catalog(); var order=await AssignTrip(await Create(details),shift.Id); var trip=order.Dispatches!.Single();
        var request=new StartDeliveryRequest(Guid.NewGuid(),1,DateTimeOffset.UtcNow);
        var reply=await driver.PostAsJsonAsync(DeliveryPath(order,trip.Id)+"/start",request); Assert.True(reply.IsSuccessStatusCode);
        Assert.Equal("in_delivery",(await reply.Content.ReadFromJsonAsync<DeliveryReceiptResponse>())!.Status);
        Assert.Equal(HttpStatusCode.Conflict,(await driver.PostAsJsonAsync(DeliveryPath(order,trip.Id)+"/complete",new CompleteDeliveryRequest(Guid.NewGuid(),2,DateTimeOffset.UtcNow,[new(trip.Items[0].Id,1,1)],120,"pix"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await fixture.OwnerA.PostAsJsonAsync(DeliveryPath(order,trip.Id)+"/start",request)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await fixture.OwnerB.PostAsJsonAsync($"/api/v1/tenants/{fixture.CompanyB.Id}/orders/{order.Id}/dispatches/{trip.Id}/start",request)).StatusCode);
        await Load(shift.Id,product.Id);
        var started=await Read<DeliveryReceiptResponse>(await driver.PostAsJsonAsync(DeliveryPath(order,trip.Id)+"/start",request));
        Assert.Equal(started.Version,(await Read<DeliveryReceiptResponse>(await driver.PostAsJsonAsync(DeliveryPath(order,trip.Id)+"/start",request))).Version);
        Assert.Equal(HttpStatusCode.Conflict,(await driver.PostAsJsonAsync(DeliveryPath(order,trip.Id)+"/complete",new CompleteDeliveryRequest(Guid.NewGuid(),1,DateTimeOffset.UtcNow,[new(trip.Items[0].Id,2,1)],240,"pix"))).StatusCode);
        Assert.Equal(10,(await Cargo(shift.Id)).Balances.Single().FullQuantity);
    }

    [Fact]
    public async Task Partial_delivery_with_short_cargo_keeps_order_in_delivery_and_automatically_prepares_remaining_trip_until_replenishment()
    {
        var (shift, driver, _) = await Driver(); using var cleanup = driver;
        var (product, details) = await Catalog(); await Load(shift.Id, product.Id);
        var order = await AssignTrip(await Create(details with { Items = [details.Items[0] with { Quantity = 12 }] }), shift.Id);
        var trip = order.Dispatches!.Single(); await StartTrip(driver, order, trip.Id);
        var request = new CompleteDeliveryRequest(Guid.NewGuid(), 2, DateTimeOffset.UtcNow, [new(trip.Items[0].Id, 3, 3)], 360, "pix");
        Assert.Equal(HttpStatusCode.Conflict, (await driver.PostAsJsonAsync(DeliveryPath(order,trip.Id)+"/complete",request with { Items=[new(trip.Items[0].Id,11,11)],PaidAmount=1320 })).StatusCode);
        var receipt = await Read<DeliveryReceiptResponse>(await driver.PostAsJsonAsync(DeliveryPath(order,trip.Id)+"/complete",request));
        var next = Assert.IsType<OrderDispatchResponse>(receipt.NextTrip);
        Assert.Equal(request.OperationId, next.Id); Assert.Equal(9, next.Items.Single().Quantity);
        var nextCargo = Assert.Single(next.Assignment.PendingCargo!);
        Assert.Equal(2, nextCargo.MissingFull);
        Assert.Equal(7, nextCargo.InPossessionFull);
        Assert.Equal(8, nextCargo.InPossessionEmpty);
        var replay = await Read<DeliveryReceiptResponse>(await driver.PostAsJsonAsync(DeliveryPath(order,trip.Id)+"/complete",request));
        Assert.Equal(next.Id, replay.NextTrip!.Id);
        order = (await fixture.OwnerA.GetFromJsonAsync<OrderResponse>(OrderPath(order)))!;
        Assert.Equal("in_delivery", order.Status); Assert.Equal(2, order.Dispatches!.Length); Assert.Equal(360, order.PaidAmount);
        Assert.Equal(7, (await Cargo(shift.Id)).Balances.Single().FullQuantity);
        (await fixture.OwnerA.PostAsJsonAsync(Root+$"/shifts/{shift.Id}/cargo", new TransferCargoRequest(Guid.NewGuid(),product.Id,"load",2,0,"REPOSICAO",2,2))).EnsureSuccessStatusCode();
        var ready = (await driver.GetFromJsonAsync<AssignedOrderPage>(Root+$"/shifts/{shift.Id}/orders"))!;
        Assert.All(ready.Items, i => { Assert.Equal(3, i.DeliveryProgress!.DeliveredQuantity); Assert.Equal(9, i.DeliveryProgress.PendingQuantity); });
        Assert.Empty(ready.Items.Single(i => i.DispatchId == next.Id).Assignment!.PendingCargo!);
        var listed = (await fixture.OwnerA.GetFromJsonAsync<OrderPage>(Root+$"/orders?unitId={Unit}&status=in_delivery"))!.Items.Single(i => i.Id == order.Id);
        Assert.Equal(9, listed.DeliveryProgress!.PendingItems.Single().Quantity); Assert.Empty(listed.Assignment!.PendingCargo!);
        Assert.Equal(9, receipt.DeliveryProgress!.PendingQuantity);
        await StartTrip(driver, order, next.Id);
        await Read<DeliveryReceiptResponse>(await driver.PostAsJsonAsync(DeliveryPath(order,next.Id)+"/complete",new CompleteDeliveryRequest(Guid.NewGuid(),2,DateTimeOffset.UtcNow,[new(next.Items[0].Id,9,9)],1080,"cash")));
        order = (await fixture.OwnerA.GetFromJsonAsync<OrderResponse>(OrderPath(order)))!;
        Assert.Equal("delivered", order.Status); Assert.Equal(1440,order.DeliveredAmount); Assert.Equal(1440,order.PaidAmount);
        Assert.All(order.Dispatches!, d=>Assert.Equal("delivered",d.Status));
        var cargo = await Cargo(shift.Id);
        Assert.Equal(0,cargo.Balances.Single().FullQuantity); Assert.Equal(17,cargo.Balances.Single().EmptyQuantity);
        Assert.Equal(2,cargo.Movements.Count(m=>m.Kind=="delivery"));
    }

    [Fact]
    public async Task Partial_delivery_cannot_consume_physical_cargo_reserved_for_an_earlier_trip()
    {
        var (shift, driver, _) = await Driver(); using var cleanup = driver;
        var (product, details) = await Catalog(); await Load(shift.Id,product.Id);
        await AssignTrip(await Create(details with { Items=[details.Items[0] with { Quantity=10 }] }),shift.Id);
        var later = await AssignTrip(await Create(details with { Items=[details.Items[0] with { Quantity=1, DeferredContainerQuantity=0 }] }),shift.Id);
        var trip=later.Dispatches!.Single(); await StartTrip(driver,later,trip.Id);
        var response=await driver.PostAsJsonAsync(DeliveryPath(later,trip.Id)+"/complete",new CompleteDeliveryRequest(Guid.NewGuid(),2,DateTimeOffset.UtcNow,[new(trip.Items[0].Id,1,1)],120,"pix"));
        Assert.Equal(HttpStatusCode.Conflict,response.StatusCode); Assert.Contains("delivery_cargo_insufficient",await response.Content.ReadAsStringAsync());
        Assert.Equal(10,(await Cargo(shift.Id)).Balances.Single().FullQuantity);
    }

    [Fact]
    public async Task Concurrent_delivery_confirmation_is_applied_once_and_invalid_receipts_do_not_change_cargo()
    {
        var (shift,driver,_)=await Driver(); using var cleanup=driver;
        var (product,details)=await Catalog(); await Load(shift.Id,product.Id);
        var order=await AssignTrip(await Create(details),shift.Id); var trip=order.Dispatches!.Single(); await StartTrip(driver,order,trip.Id);
        var request=new CompleteDeliveryRequest(Guid.NewGuid(),2,DateTimeOffset.UtcNow,[new(trip.Items[0].Id,2,1)],240m,"pix");
        Assert.Equal(HttpStatusCode.Conflict,(await driver.PostAsJsonAsync(DeliveryPath(order,trip.Id)+"/complete",request with { Items=[new(trip.Items[0].Id,3,1)] })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await driver.PostAsJsonAsync(DeliveryPath(order,trip.Id)+"/complete",request with { PaidAmount=241m })).StatusCode);
        var replies=await Task.WhenAll(driver.PostAsJsonAsync(DeliveryPath(order,trip.Id)+"/complete",request),driver.PostAsJsonAsync(DeliveryPath(order,trip.Id)+"/complete",request with { OperationId=Guid.NewGuid() }));
        Assert.Single(replies,r=>r.IsSuccessStatusCode); Assert.Single(replies,r=>r.StatusCode==HttpStatusCode.Conflict);
        var cargo=await Cargo(shift.Id); Assert.Equal(8,cargo.Balances.Single().FullQuantity); Assert.Single(cargo.Movements,m=>m.Kind=="delivery");
    }

    [Fact]
    public async Task Delivery_cannot_create_unauthorized_credit_or_container_debt()
    {
        var (shift,driver,_)=await Driver(); using var cleanup=driver;
        var (product,details)=await Catalog(); await Load(shift.Id,product.Id);
        var customer=await Read<CustomerResponse>(await fixture.OwnerA.PostAsJsonAsync(Root+"/customers",new CreateCustomerRequest("SEM PRAZO","41999996666",[new(null,"CASA",new("80000000","RUA","10","CENTRO","CURITIBA","PR"),true)])));
        details=details with { CustomerId=customer.Id,CustomerAddressId=customer.Addresses[0].Id,PaymentTiming="on_delivery",Items=[details.Items[0] with { DeferredContainerQuantity=0 }] };
        var order=await AssignTrip(await Create(details),shift.Id); var trip=order.Dispatches!.Single(); await StartTrip(driver,order,trip.Id);
        var request=new CompleteDeliveryRequest(Guid.NewGuid(),2,DateTimeOffset.UtcNow,[new(trip.Items[0].Id,2,2)],0,"unspecified");
        Assert.Equal(HttpStatusCode.Conflict,(await driver.PostAsJsonAsync(DeliveryPath(order,trip.Id)+"/complete",request)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await driver.PostAsJsonAsync(DeliveryPath(order,trip.Id)+"/complete",request with { PaidAmount=240,PaymentMethod="cash",Items=[new(trip.Items[0].Id,2,1)] })).StatusCode);
        await using (var connection = new NpgsqlConnection(fixture.RuntimeConnection))
        {
            await connection.OpenAsync(); await using var transaction = await connection.BeginTransactionAsync();
            await using var scope = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenant, true)", connection, transaction);
            scope.Parameters.AddWithValue("tenant", fixture.CompanyA.Id.ToString()); await scope.ExecuteScalarAsync();
            await using var bypass = new NpgsqlCommand("UPDATE order_dispatch_items SET delivered_quantity=quantity,collected_quantity=0 WHERE tenant_id=@tenant AND dispatch_id=@trip", connection, transaction);
            bypass.Parameters.AddWithValue("tenant", fixture.CompanyA.Id); bypass.Parameters.AddWithValue("trip", trip.Id);
            var failure = await Assert.ThrowsAsync<PostgresException>(() => bypass.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.CheckViolation, failure.SqlState); await transaction.RollbackAsync();
        }
        Assert.Equal(10,(await Cargo(shift.Id)).Balances.Single().FullQuantity);
        await Read<DeliveryReceiptResponse>(await driver.PostAsJsonAsync(DeliveryPath(order,trip.Id)+"/complete",request with { PaidAmount=240,PaymentMethod="cash" }));
    }
}
