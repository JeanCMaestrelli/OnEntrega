using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.IntegrationTests;

public sealed class ContainerLedgerTests(AccessFixture fixture) : IClassFixture<AccessFixture>
{
    private string Root => $"/api/v1/tenants/{fixture.CompanyA.Id}";
    private static CustomerAddressRequest Address() => new(null, "Casa", new("01001000", "Praça da Sé", "1", "Sé", "São Paulo", "SP"), true);
    private static UpdateCustomerRequest Edit(CustomerResponse c, bool? allow = null) => new(c.Name, c.PhoneNumber,
        c.Addresses.Select(a => new CustomerAddressRequest(a.Id, a.Label, a.AddressDetails, a.IsPrimary, a.Complement, a.Reference)).ToArray(), c.IsActive, c.Version,
        AllowContainerReturnLater: allow);
    private async Task<(CustomerResponse Customer, ProductResponse Product, string Ledger)> Setup(string name, AccessFixture? scope = null)
    {
        var f = scope ?? fixture; var root = $"/api/v1/tenants/{f.CompanyA.Id}";
        var customerReply = await f.OwnerA.PostAsJsonAsync(root + "/customers", new CreateCustomerRequest(name, "41999998888", [Address()], AllowContainerReturnLater: true));
        customerReply.EnsureSuccessStatusCode(); var customer = (await customerReply.Content.ReadFromJsonAsync<CustomerResponse>())!;
        var productReply = await f.OwnerA.PostAsJsonAsync(root + "/products", new CreateProductRequest(name, name, 10m, null, null));
        productReply.EnsureSuccessStatusCode(); var product = (await productReply.Content.ReadFromJsonAsync<ProductResponse>())!;
        return (customer, product, root + $"/customers/{customer.Id}/containers");
    }
    private CreateContainerDebtRequest Debt(Guid product, int quantity = 3) => new(Guid.NewGuid(), fixture.CompanyA.InitialUnitId, product, quantity, " Ficou com o cliente ", " Entrega anotada ");
    private static async Task<ContainerEntryResponse> Created(HttpResponseMessage reply)
    {
        Assert.Equal(HttpStatusCode.Created, reply.StatusCode); return (await reply.Content.ReadFromJsonAsync<ContainerEntryResponse>())!;
    }
    private async Task<ContainerDebtPage> List(string ledger, Guid? unit = null, string status = "all") =>
        (await fixture.OwnerA.GetFromJsonAsync<ContainerDebtPage>($"{ledger}?unitId={unit ?? fixture.CompanyA.InitialUnitId}&status={status}"))!;
    private async Task<StockBalanceResponse> Balance(Guid product) =>
        (await fixture.OwnerA.GetFromJsonAsync<StockBalanceResponse>($"{Root}/inventory/balances/{product}?unitId={fixture.CompanyA.InitialUnitId}"))!;

    [Fact]
    public async Task Policy_is_independent_from_credit_and_requires_company_wide_administration()
    {
        var (customer, _, _) = await Setup("POLITICA"); Assert.False(customer.AllowPayLater); Assert.True(customer.AllowContainerReturnLater);
        var person = await fixture.NewUserAsync(); using var reader = person.Client;
        var roles = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!;
        var link = (await (await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(person.Id, roles.Single(r => r.Name == "Atendente").Id, false, [fixture.CompanyA.InitialUnitId]))).Content.ReadFromJsonAsync<MemberResponse>())!;
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync(Root + "/customers", new CreateCustomerRequest("Não autorizado", "41999997777", [Address()], AllowContainerReturnLater: true))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PutAsJsonAsync(Root + "/customers/" + customer.Id, Edit(customer, false))).StatusCode);
        var renamed = await reader.PutAsJsonAsync(Root + "/customers/" + customer.Id, Edit(customer) with { Name = "Nome atualizado" }); renamed.EnsureSuccessStatusCode();
        customer = (await renamed.Content.ReadFromJsonAsync<CustomerResponse>())!; Assert.True(customer.AllowContainerReturnLater); Assert.Equal(1, customer.ContainerPolicyVersion);
        (await fixture.OwnerA.PutAsJsonAsync(Root + "/members/" + link.Id, new UpdateMemberRequest("Admin da filial", roles.Single(r => r.Name == "Administrador").Id, false, [fixture.CompanyA.InitialUnitId], link.Version))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PutAsJsonAsync(Root + "/customers/" + customer.Id, Edit(customer, false))).StatusCode);
        var revoked = await fixture.OwnerA.PutAsJsonAsync(Root + "/customers/" + customer.Id, Edit(customer, false)); revoked.EnsureSuccessStatusCode();
        customer = (await revoked.Content.ReadFromJsonAsync<CustomerResponse>())!; Assert.False(customer.AllowContainerReturnLater); Assert.False(customer.AllowPayLater);
        Assert.Equal(2, customer.ContainerPolicyVersion); Assert.Equal(1, customer.CreditPolicyVersion);
        using var cookie = await fixture.LoginAsync("owner-a@test.invalid", cookies: true);
        Assert.Equal(HttpStatusCode.BadRequest, (await cookie.PutAsJsonAsync(Root + "/customers/" + customer.Id, Edit(customer, true))).StatusCode);
    }

    [Fact]
    public async Task Partial_returns_keep_history_and_atomically_receive_empty_stock_without_touching_full_stock()
    {
        var (customer, product, ledger) = await Setup("PARCIAIS");
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/inventory/movements", new CreateStockMovementRequest(Guid.NewGuid(), fixture.CompanyA.InitialUnitId, product.Id, "entry", 10, 0, "Carga inicial", 0))).EnsureSuccessStatusCode();
        var request = Debt(product.Id); var opened = await Created(await fixture.OwnerA.PostAsJsonAsync(ledger, request));
        Assert.Equal(10, (await Balance(product.Id)).FullQuantity); Assert.Equal(0, (await Balance(product.Id)).EmptyQuantity);
        var returnRequest = new ReturnContainersRequest(Guid.NewGuid(), 2, "Recebido na base", 1);
        var partial = await Created(await fixture.OwnerA.PostAsJsonAsync($"{ledger}/{opened.DebtId}/returns", returnRequest));
        Assert.Equal(1, partial.PendingAfter); Assert.NotNull(partial.StockMovementId);
        var list = await List(ledger, status: "partial"); Assert.Single(list.Items); Assert.Equal("partial", list.Items[0].Status); Assert.Equal(2, list.Items[0].ReturnedQuantity);
        Assert.Equal(1, list.Balances[0].PendingQuantity); Assert.Equal(2, (await Balance(product.Id)).EmptyQuantity);
        var replay = await fixture.OwnerA.PostAsJsonAsync($"{ledger}/{opened.DebtId}/returns", returnRequest); Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(partial, await replay.Content.ReadFromJsonAsync<ContainerEntryResponse>());
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync($"{ledger}/{opened.DebtId}/returns", returnRequest with { OperationId = Guid.NewGuid(), ExpectedVersion = 2 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync($"{ledger}/{opened.DebtId}/returns", returnRequest with { Quantity = 1 })).StatusCode);
        // Revocation and inactivity block new debts, but do not erase existing obligations or prevent returns.
        (await fixture.OwnerA.PutAsJsonAsync(Root + "/customers/" + customer.Id, Edit(customer, false) with { IsActive = false })).EnsureSuccessStatusCode();
        (await fixture.OwnerA.PutAsJsonAsync(Root + "/products/" + product.Id, new UpdateProductRequest(product.Code, product.Name, product.ExchangePrice, null, null, false, product.Version))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(ledger, request with { OperationId = Guid.NewGuid() })).StatusCode);
        await Created(await fixture.OwnerA.PostAsJsonAsync($"{ledger}/{opened.DebtId}/returns", returnRequest with { OperationId = Guid.NewGuid(), Quantity = 1, ExpectedVersion = 2 }));
        list = await List(ledger, status: "returned"); Assert.Equal("returned", Assert.Single(list.Items).Status); Assert.Equal(0, list.Balances[0].PendingQuantity);
        Assert.Empty((await List(ledger, status: "pending")).Items);
        Assert.Equal(10, (await Balance(product.Id)).FullQuantity); Assert.Equal(3, (await Balance(product.Id)).EmptyQuantity);
        var history = (await fixture.OwnerA.GetFromJsonAsync<ContainerEntryPage>($"{ledger}/history?unitId={request.UnitId}"))!;
        Assert.Equal(3, history.Total); Assert.Equal("return", history.Items[0].Kind); Assert.Equal("FICOU COM O CLIENTE", history.Items[^1].Reason);
        Assert.All(history.Items, entry => { Assert.False(string.IsNullOrWhiteSpace(entry.ActorName)); Assert.Equal("ENTREGA ANOTADA", entry.Reference); });
        var originalReplay = await fixture.OwnerA.PostAsJsonAsync(ledger, request); Assert.Equal(HttpStatusCode.OK, originalReplay.StatusCode);
        Assert.Equal(opened, await originalReplay.Content.ReadFromJsonAsync<ContainerEntryResponse>());
    }

    [Fact]
    public async Task Roles_units_customers_and_tenants_cannot_cross_container_boundaries()
    {
        var (customer, product, ledger) = await Setup("ESCOPO-CASCOS"); var request = Debt(product.Id);
        var other = (await (await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("Outra filial", "Rua"))).Content.ReadFromJsonAsync<UnitResponse>())!;
        var opened = await Created(await fixture.OwnerA.PostAsJsonAsync(ledger, request with { UnitId = other.Id }));
        var person = await fixture.NewUserAsync(); using var client = person.Client;
        var roles = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!;
        var linked = (await (await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(person.Id, roles.Single(r => r.Name == "Atendente").Id, false, [request.UnitId]))).Content.ReadFromJsonAsync<MemberResponse>())!;
        Assert.Empty((await client.GetFromJsonAsync<ContainerDebtPage>($"{ledger}?unitId={request.UnitId}"))!.Items);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{ledger}?unitId={other.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{ledger}/history?unitId={other.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(ledger, request)).StatusCode);
        (await fixture.OwnerA.PutAsJsonAsync(Root + "/members/" + linked.Id, new UpdateMemberRequest("Admin limitado", roles.Single(r => r.Name == "Administrador").Id, false, [request.UnitId], linked.Version))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync($"{ledger}/{opened.DebtId}/returns", new ReturnContainersRequest(Guid.NewGuid(), 1, "Não permitido", 1))).StatusCode);
        await Created(await client.PostAsJsonAsync(ledger, request with { OperationId = Guid.NewGuid() }));
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.PostAsJsonAsync(ledger, request with { OperationId = Guid.NewGuid(), UnitId = fixture.CompanyB.InitialUnitId })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.GetAsync($"{ledger}?unitId={request.UnitId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.Platform.GetAsync($"{ledger}?unitId={request.UnitId}")).StatusCode);
        var otherCustomer = await Setup("OUTRO-CLIENTE");
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.PostAsJsonAsync($"{otherCustomer.Ledger}/{opened.DebtId}/returns", new ReturnContainersRequest(Guid.NewGuid(), 1, "Cliente errado", 1))).StatusCode);
        Assert.Equal(3, Assert.Single((await List(ledger, other.Id)).Items).PendingQuantity);
    }

    [Fact]
    public async Task Invalid_stale_and_conflicting_operations_are_rolled_back_and_lists_are_paginated()
    {
        var (_, product, ledger) = await Setup("VALIDAR-CASCOS"); var request = Debt(product.Id);
        foreach (var invalid in new[] { request with { Quantity = 0 }, request with { Quantity = -1 }, request with { Reason = " " }, request with { OperationId = Guid.Empty } })
            Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(ledger, invalid)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.PostAsJsonAsync(ledger, request with { ProductId = Guid.NewGuid() })).StatusCode);
        var opened = await Created(await fixture.OwnerA.PostAsJsonAsync(ledger, request));
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(ledger, request with { Quantity = 4 })).StatusCode);
        var returnRequest = new ReturnContainersRequest(Guid.NewGuid(), 1, "Recebido na base", 9);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync($"{ledger}/{opened.DebtId}/returns", returnRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync($"{ledger}/{opened.DebtId}/returns", returnRequest with { ExpectedVersion = 0 })).StatusCode);
        var stockId = Guid.NewGuid();
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/inventory/movements", new CreateStockMovementRequest(stockId, request.UnitId, product.Id, "entry", 0, 1, "Já registrado", 0))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync($"{ledger}/{opened.DebtId}/returns", returnRequest with { OperationId = stockId, ExpectedVersion = 1 })).StatusCode);
        Assert.Equal(0, (await List(ledger)).Items[0].ReturnedQuantity); Assert.Equal(1, (await Balance(product.Id)).EmptyQuantity);
        for (var i = 0; i < 20; i++) await Created(await fixture.OwnerA.PostAsJsonAsync(ledger, request with { OperationId = Guid.NewGuid(), Reference = $"Entrega {i}" }));
        var first = await List(ledger); Assert.Equal(21, first.Total); Assert.Equal(20, first.Items.Length); Assert.Equal(63, first.Balances[0].PendingQuantity);
        Assert.Single((await fixture.OwnerA.GetFromJsonAsync<ContainerDebtPage>($"{ledger}?unitId={request.UnitId}&page=2"))!.Items);
        var events = (await fixture.OwnerA.GetFromJsonAsync<ContainerEntryPage>($"{ledger}/history?unitId={request.UnitId}&page=2"))!; Assert.Equal(21, events.Total); Assert.Single(events.Items);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.GetAsync($"{ledger}?unitId={request.UnitId}&status=invalid")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.GetAsync($"{ledger}/history?unitId={request.UnitId}&pageSize=101")).StatusCode);
    }

    [Fact]
    public async Task Concurrent_retries_and_returns_are_serialized_without_duplicating_debt_or_stock()
    {
        var parallel = new AccessFixture { PoolSize = 4 }; await parallel.InitializeAsync();
        try
        {
            var (_, product, ledger) = await Setup("CONCORRENCIA-CASCOS", parallel);
            var request = new CreateContainerDebtRequest(Guid.NewGuid(), parallel.CompanyA.InitialUnitId, product.Id, 3, "Primeiro lançamento");
            var replies = await Task.WhenAll(parallel.OwnerA.PostAsJsonAsync(ledger, request), parallel.OwnerA.PostAsJsonAsync(ledger, request));
            Assert.All(replies, r => Assert.True(r.IsSuccessStatusCode)); Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Created);
            var returning = new ReturnContainersRequest(Guid.NewGuid(), 2, "Retorno parcial", 1);
            replies = await Task.WhenAll(parallel.OwnerA.PostAsJsonAsync($"{ledger}/{request.OperationId}/returns", returning), parallel.OwnerA.PostAsJsonAsync($"{ledger}/{request.OperationId}/returns", returning));
            Assert.All(replies, r => Assert.True(r.IsSuccessStatusCode)); Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Created);
            returning = returning with { OperationId = Guid.NewGuid(), Quantity = 1, ExpectedVersion = 2 };
            replies = await Task.WhenAll(parallel.OwnerA.PostAsJsonAsync($"{ledger}/{request.OperationId}/returns", returning), parallel.OwnerA.PostAsJsonAsync($"{ledger}/{request.OperationId}/returns", returning with { OperationId = Guid.NewGuid() }));
            Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Created); Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Conflict);
            var root = $"/api/v1/tenants/{parallel.CompanyA.Id}";
            var balance = (await parallel.OwnerA.GetFromJsonAsync<StockBalanceResponse>($"{root}/inventory/balances/{product.Id}?unitId={request.UnitId}"))!;
            Assert.Equal(3, balance.EmptyQuantity); Assert.Equal(2, balance.Version);
            var otherUnit = (await (await parallel.OwnerA.PostAsJsonAsync(root + "/units", new CreateUnitRequest("Outra base", "Rua"))).Content.ReadFromJsonAsync<UnitResponse>())!;
            var sameId = request with { OperationId = Guid.NewGuid() };
            replies = await Task.WhenAll(parallel.OwnerA.PostAsJsonAsync(ledger, sameId), parallel.OwnerA.PostAsJsonAsync(ledger, sameId with { UnitId = otherUnit.Id }));
            Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Created); Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Conflict);
        }
        finally { await parallel.DisposeAsync(); }
    }

    [Fact]
    public async Task Database_enforces_tenant_keys_quantities_and_immutable_history()
    {
        var (_, product, ledger) = await Setup("SQL-CASCOS"); var request = Debt(product.Id); await Created(await fixture.OwnerA.PostAsJsonAsync(ledger, request));
        await using var connection = new NpgsqlConnection(fixture.RuntimeConnection); await connection.OpenAsync();
        foreach (var table in new[] { "customer_container_debts", "customer_container_entries" }) Assert.Equal(0L, await new NpgsqlCommand($"SELECT count(*) FROM {table}", connection).ExecuteScalarAsync());
        foreach (var sql in new[] { "DELETE FROM customer_container_entries", "UPDATE customer_container_entries SET reason='ALTERADO'", "DELETE FROM customer_container_debts", "UPDATE customer_container_debts SET quantity=4, version=version+1", "UPDATE customer_container_debts SET returned_quantity=99, version=version+1" })
        {
            await using var tx = await connection.BeginTransactionAsync(); var context = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenant, true)", connection); context.Parameters.AddWithValue("tenant", fixture.CompanyA.Id.ToString()); await context.ExecuteNonQueryAsync();
            Assert.Equal(PostgresErrorCodes.CheckViolation, (await Assert.ThrowsAsync<PostgresException>(() => new NpgsqlCommand(sql, connection).ExecuteNonQueryAsync())).SqlState); await tx.RollbackAsync();
        }
        await using (var tx = await connection.BeginTransactionAsync())
        {
            var context = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenant, true)", connection); context.Parameters.AddWithValue("tenant", fixture.CompanyA.Id.ToString()); await context.ExecuteNonQueryAsync();
            var insert = new NpgsqlCommand("INSERT INTO customer_container_debts (tenant_id,id,customer_id,unit_id,product_id,quantity,returned_quantity,version,policy_version,created_at) VALUES (@tenant,@id,@customer,@unit,@product,1,0,1,1,now())", connection);
            insert.Parameters.AddWithValue("tenant", fixture.CompanyA.Id); insert.Parameters.AddWithValue("id", Guid.NewGuid()); insert.Parameters.AddWithValue("customer", Guid.NewGuid()); insert.Parameters.AddWithValue("unit", fixture.CompanyB.InitialUnitId); insert.Parameters.AddWithValue("product", product.Id);
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, (await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync())).SqlState); await tx.RollbackAsync();
        }
    }

    [Fact]
    public async Task Inactive_unit_and_stock_overflow_reject_returns_without_changing_the_obligation()
    {
        var (_, product, ledger) = await Setup("LIMITE-CASCOS"); var request = Debt(product.Id); await Created(await fixture.OwnerA.PostAsJsonAsync(ledger, request));
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/inventory/movements", new CreateStockMovementRequest(Guid.NewGuid(), request.UnitId, product.Id, "entry", 0, int.MaxValue, "Estoque limite", 0))).EnsureSuccessStatusCode();
        var returning = new ReturnContainersRequest(Guid.NewGuid(), 1, "Retorno na base", 1);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync($"{ledger}/{request.OperationId}/returns", returning)).StatusCode);
        Assert.Equal(3, (await List(ledger)).Items[0].PendingQuantity);
        // Use another branch so this fixture's primary unit remains available to other tests.
        var otherUnit = (await (await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("Inativa cascos", "Rua"))).Content.ReadFromJsonAsync<UnitResponse>())!;
        request = request with { OperationId = Guid.NewGuid(), UnitId = otherUnit.Id }; await Created(await fixture.OwnerA.PostAsJsonAsync(ledger, request));
        var ctx = new TenantContext();
        await using (var db = fixture.OpenRuntimeContext(ctx))
        {
            await using var tx = await TenantTransaction.BeginAsync(db, fixture.UserA, default);
            await TenantTransaction.SelectTenantAsync(db, ctx, fixture.CompanyA.Id, fixture.UserA, default);
            (await db.Units.SingleAsync(u => u.Id == otherUnit.Id)).IsActive = false; await db.SaveChangesAsync(); await tx.CommitAsync();
        }
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync($"{ledger}/{request.OperationId}/returns", returning)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(ledger, request with { OperationId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(3, Assert.Single((await List(ledger, otherUnit.Id)).Items).PendingQuantity);
    }
}
