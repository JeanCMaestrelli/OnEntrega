using System.Net;
using System.Net.Http.Json;
using Npgsql;
using OnEntrega.Contracts.V1;

namespace OnEntrega.IntegrationTests;

public sealed partial class OrderAssignmentTests
{
    [Fact]
    public async Task Driver_order_status_filters_keep_completed_history_out_of_the_active_page()
    {
        var (order, driver) = await UnpaidDelivery(partial: true); using var cleanup = driver;
        var shiftId = order.Assignment!.ShiftId;
        var path = Root + $"/shifts/{shiftId}/orders";
        var active = (await driver.GetFromJsonAsync<AssignedOrderPage>(path + "?status=active"))!;
        Assert.Equal(1, active.Total); Assert.Equal("assigned", Assert.Single(active.Items).Dispatches![0].Status);
        Assert.Equal(1, (await driver.GetFromJsonAsync<AssignedOrderPage>(path + "?status=delivered"))!.Total);
        Assert.Equal(1, (await driver.GetFromJsonAsync<AssignedOrderPage>(path + "?status=assigned"))!.Total);
        Assert.Equal(0, (await driver.GetFromJsonAsync<AssignedOrderPage>(path + "?status=in_delivery"))!.Total);
        var trip = active.Items[0];
        await Read<DeliveryReceiptResponse>(await driver.PostAsJsonAsync(OrderPath(order) + $"/dispatches/{trip.DispatchId}/start", new StartDeliveryRequest(Guid.NewGuid(), 1, DateTimeOffset.UtcNow)));
        Assert.Equal(0, (await driver.GetFromJsonAsync<AssignedOrderPage>(path + "?status=assigned"))!.Total);
        Assert.Equal("in_delivery", Assert.Single((await driver.GetFromJsonAsync<AssignedOrderPage>(path + "?status=in_delivery"))!.Items).Dispatches![0].Status);
        var history = (await driver.GetFromJsonAsync<AssignedOrderPage>(path + "?status=delivered&page=2"))!;
        Assert.Equal(1, history.Total); Assert.Empty(history.Items);
        Assert.Equal(2, (await driver.GetFromJsonAsync<AssignedOrderPage>(path))!.Total); // Existing clients retain their response.
        Assert.Equal(HttpStatusCode.BadRequest, (await driver.GetAsync(path + "?status=invalid")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.GetAsync(path + "?status=delivered")).StatusCode);
    }
    [Fact]
    public async Task Financial_receipts_have_forced_rls_immutable_history_and_database_overpayment_guard()
    {
        var (order, driver) = await UnpaidDelivery(); using var cleanup = driver;
        await Read<PaymentReceiptResponse>(await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/payments",
            new ReceiveOrderPaymentRequest(Guid.NewGuid(), 10, 240, "pix", "Recebido na central")));
        await using var connection = new NpgsqlConnection(fixture.RuntimeConnection); await connection.OpenAsync();
        Assert.Equal(0L, await new NpgsqlCommand("SELECT count(*) FROM order_payments", connection).ExecuteScalarAsync());
        Assert.Equal(true, await new NpgsqlCommand("SELECT relrowsecurity AND relforcerowsecurity FROM pg_class WHERE relname='order_payments'", connection).ExecuteScalarAsync());
        await using var tx = await connection.BeginTransactionAsync();
        var context = new NpgsqlCommand("SELECT set_config('app.tenant_id',@tenant,true)", connection); context.Parameters.AddWithValue("tenant", fixture.CompanyA.Id.ToString()); await context.ExecuteNonQueryAsync();
        Assert.Equal(1L, await new NpgsqlCommand("SELECT count(*) FROM order_payments", connection).ExecuteScalarAsync());
        Assert.Equal(0, await new NpgsqlCommand("UPDATE order_payments SET amount=1", connection).ExecuteNonQueryAsync());
        Assert.Equal(0, await new NpgsqlCommand("DELETE FROM order_payments", connection).ExecuteNonQueryAsync());
        // Name columns explicitly: physical order is not part of the persistence contract.
        var invalid = new NpgsqlCommand("INSERT INTO order_payments (tenant_id,id,unit_id,order_id,amount,method,notes,request_hash,actor_membership_id,actor_name,received_at) SELECT tenant_id,gen_random_uuid(),unit_id,order_id,241,method,notes,request_hash,actor_membership_id,actor_name,received_at FROM order_payments", connection);
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => invalid.ExecuteNonQueryAsync())).SqlState);
        await tx.RollbackAsync();
    }
    private async Task<(OrderResponse Order, HttpClient Driver)> UnpaidDelivery(bool partial = false)
    {
        var (shift, driver, _) = await Driver();
        var (product, details) = await Catalog(); await Load(shift.Id, product.Id);
        var order = await Create(details);
        var assigned = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/assign", new AssignOrderRequest(Guid.NewGuid(), shift.Id, order.Version)));
        var trip = Assert.Single(assigned.Dispatches!);
        await Read<DeliveryReceiptResponse>(await driver.PostAsJsonAsync(OrderPath(order) + $"/dispatches/{trip.Id}/start", new StartDeliveryRequest(Guid.NewGuid(), trip.Version, DateTimeOffset.UtcNow)));
        await Read<DeliveryReceiptResponse>(await driver.PostAsJsonAsync(OrderPath(order) + $"/dispatches/{trip.Id}/complete",
            new CompleteDeliveryRequest(Guid.NewGuid(), 2, DateTimeOffset.UtcNow, [new(trip.Items[0].Id, partial ? 1 : 2, 0)], 0, "unspecified")));
        return ((await fixture.OwnerA.GetFromJsonAsync<OrderResponse>(OrderPath(order)))!, driver);
    }

    [Fact]
    public async Task Payment_and_container_obligations_stay_visible_after_delivery_and_clear_independently()
    {
        var (order, driver) = await UnpaidDelivery(); using var cleanup = driver;
        Assert.Equal("delivered", order.Status); Assert.Equal(240, order.Obligations!.PendingPayment); Assert.Equal(2, order.Obligations.PendingContainers);
        var path = OrderPath(order) + "/payments";
        var receive = new ReceiveOrderPaymentRequest(Guid.NewGuid(), 100, 240, "pix", "Recebimento na central");
        var receipt = await Read<PaymentReceiptResponse>(await fixture.OwnerA.PostAsJsonAsync(path, receive));
        Assert.Equal(receipt, await Read<PaymentReceiptResponse>(await fixture.OwnerA.PostAsJsonAsync(path, receive)));
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(path, receive with { Amount = 90 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(path, receive with { OperationId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(path, receive with { OperationId = Guid.NewGuid(), Amount = 141, ExpectedPendingPayment = 140 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(path, receive with { OperationId = Guid.NewGuid(), Amount = 1.001m })).StatusCode);
        var list = (await fixture.OwnerA.GetFromJsonAsync<OrderPage>(Root + $"/orders?unitId={Unit}&status=all&obligation=payment&pageSize=1"))!;
        Assert.Equal(140, Assert.Single(list.Items).Obligations!.PendingPayment); Assert.Equal(140, list.ObligationsSummary!.PendingPayment);
        var customers = (await fixture.OwnerA.GetFromJsonAsync<CustomerPage>(Root + "/customers?obligation=payment"))!;
        Assert.Equal(140, Assert.Single(customers.Items).PendingPayment); Assert.Equal(2, customers.Items[0].PendingContainers);
        var ledger = Root + $"/customers/{order.CustomerId}/payments?unitId={Unit}";
        Assert.Equal(140, (await fixture.OwnerA.GetFromJsonAsync<CustomerPaymentPage>(ledger))!.PendingPayment);
        Assert.Single((await fixture.OwnerA.GetFromJsonAsync<CustomerPaymentPage>(ledger + "&orderId=" + order.Id))!.Items);
        Assert.Empty((await fixture.OwnerA.GetFromJsonAsync<CustomerPaymentPage>(ledger + "&orderId=" + Guid.NewGuid()))!.Items);
        await Read<PaymentReceiptResponse>(await fixture.OwnerA.PostAsJsonAsync(path, receive with { OperationId = Guid.NewGuid(), Amount = 140, ExpectedPendingPayment = 140 }));
        Assert.Empty((await fixture.OwnerA.GetFromJsonAsync<OrderPage>(Root + $"/orders?unitId={Unit}&status=all&obligation=payment"))!.Items);
        Assert.Single((await fixture.OwnerA.GetFromJsonAsync<OrderPage>(Root + $"/orders?unitId={Unit}&status=delivered&obligation=containers"))!.Items);
        var debtsPath = Root + $"/customers/{order.CustomerId}/containers";
        var debt = Assert.Single((await fixture.OwnerA.GetFromJsonAsync<ContainerDebtPage>(debtsPath + $"?unitId={Unit}"))!.Items);
        await Read<ContainerEntryResponse>(await fixture.OwnerA.PostAsJsonAsync(debtsPath + $"/{debt.Id}/returns", new ReturnContainersRequest(Guid.NewGuid(), 2, "Recebidos na filial", debt.Version)));
        var current = (await fixture.OwnerA.GetFromJsonAsync<OrderResponse>(OrderPath(order)))!;
        Assert.Equal("delivered", current.Status); Assert.Equal(0, current.Obligations!.PendingPayment); Assert.Equal(0, current.Obligations.PendingContainers);
        Assert.Equal(240, current.Obligations.ReceivedAmount); Assert.Equal(2, current.Obligations.ReceiptCount);
        Assert.Equal(0, Assert.Single(current.Dispatches!).PaidAmount); // Historical driver receipt remains unchanged.
        Assert.Empty((await fixture.OwnerA.GetFromJsonAsync<OrderPage>(Root + $"/orders?unitId={Unit}&obligation=any&status=all"))!.Items);
        var history = (await fixture.OwnerA.GetFromJsonAsync<PaymentReceiptPage>(Root + $"/customers/{order.CustomerId}/payments/history?unitId={Unit}"))!;
        Assert.Equal(2, history.Total); Assert.All(history.Items, p => Assert.False(string.IsNullOrWhiteSpace(p.ActorName)));
    }

    [Fact]
    public async Task Concurrent_receipts_cannot_overpay_and_partial_delivery_never_charges_unfulfilled_products()
    {
        var (order, driver) = await UnpaidDelivery(partial: true); using var cleanup = driver;
        Assert.Equal(240, order.Total); Assert.Equal(120, order.Obligations!.PendingPayment);
        var request = new ReceiveOrderPaymentRequest(Guid.NewGuid(), 100, 120, "cash", "Pagamento parcial");
        var replies = await Task.WhenAll(fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/payments", request),
            fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/payments", request with { OperationId = Guid.NewGuid() }));
        Assert.Single(replies, r => r.IsSuccessStatusCode); Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(20, (await fixture.OwnerA.GetFromJsonAsync<OrderResponse>(OrderPath(order)))!.Obligations!.PendingPayment);
        var paged = (await fixture.OwnerA.GetFromJsonAsync<OrderPage>(Root + $"/orders?unitId={Unit}&obligation=payment&status=all&pageSize=1&page=2"))!;
        Assert.Equal(1, paged.Total); Assert.Empty(paged.Items); Assert.Equal(20, paged.ObligationsSummary!.PendingPayment);
    }

    [Fact]
    public async Task Payments_respect_company_unit_and_driver_boundaries()
    {
        var (order, driver) = await UnpaidDelivery(); using var cleanup = driver;
        var request = new ReceiveOrderPaymentRequest(Guid.NewGuid(), 10, 240, "pix", "Pagamento na central");
        var ledger = Root + $"/customers/{order.CustomerId}/payments?unitId={Unit}";
        Assert.Equal(HttpStatusCode.Forbidden, (await driver.GetAsync(ledger)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await driver.PostAsJsonAsync(OrderPath(order) + "/payments", request)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.GetAsync(ledger)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.PostAsJsonAsync($"/api/v1/tenants/{fixture.CompanyB.Id}/orders/{order.Id}/payments", request)).StatusCode);
        var otherUnit = await Read<UnitResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("Outra filial", "Rua")));
        var person = await fixture.NewUserAsync(); using var limited = person.Client;
        var role = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!.Single(r => r.Name == "Atendente");
        await Read<MemberResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(person.Id, role.Id, false, [otherUnit.Id])));
        Assert.Equal(HttpStatusCode.NotFound, (await limited.GetAsync(ledger)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await limited.PostAsJsonAsync(OrderPath(order) + "/payments", request)).StatusCode);
        Assert.Empty((await limited.GetFromJsonAsync<CustomerPage>(Root + "/customers?obligation=payment"))!.Items);
        var summary = Assert.Single((await limited.GetFromJsonAsync<CustomerPage>(Root + "/customers"))!.Items);
        Assert.Equal(0, summary.PendingPayment); Assert.Equal(0, summary.PendingContainers);
    }
}
