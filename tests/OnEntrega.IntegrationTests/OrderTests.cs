using System.Net;
using System.Net.Http.Json;
using Npgsql;
using OnEntrega.Contracts.V1;

namespace OnEntrega.IntegrationTests;

public sealed class OrderTests(AccessFixture fixture) : IClassFixture<AccessFixture>
{
    private string Root => $"/api/v1/tenants/{fixture.CompanyA.Id}";
    private static CustomerAddressRequest Address() => new(null, "Casa", new("01001000", "Praça da Sé", "10", "Sé", "São Paulo", "SP"), true, "apto 2", "portão azul");
    private async Task<(CustomerResponse Customer, ProductResponse Product, OrderDetailsRequest Details)> Setup(string code, AccessFixture? scope = null, bool authorized = true)
    {
        var f = scope ?? fixture; var root = $"/api/v1/tenants/{f.CompanyA.Id}";
        var c = await f.OwnerA.PostAsJsonAsync(root + "/customers", new CreateCustomerRequest(code, "41999997777", [Address()], authorized, AllowContainerReturnLater: authorized)); c.EnsureSuccessStatusCode();
        var p = await f.OwnerA.PostAsJsonAsync(root + "/products", new CreateProductRequest(code, code, 10m, 40m, 30m)); p.EnsureSuccessStatusCode();
        var customer = (await c.Content.ReadFromJsonAsync<CustomerResponse>())!; var product = (await p.Content.ReadFromJsonAsync<ProductResponse>())!;
        return (customer, product, new(f.CompanyA.InitialUnitId, customer.Id, customer.Addresses[0].Id, "whatsapp", "on_delivery", "card", [new(product.Id, "exchange", 2, authorized ? 1 : 0, product.Version)], " portão azul "));
    }
    private static async Task<OrderResponse> Read(HttpResponseMessage reply, HttpStatusCode status = HttpStatusCode.Created)
    {
        Assert.Equal(status, reply.StatusCode); return (await reply.Content.ReadFromJsonAsync<OrderResponse>())!;
    }
    private async Task<OrderResponse> Create(OrderDetailsRequest d) => await Read(await fixture.OwnerA.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(), d)));

    [Fact]
    public async Task Orders_freeze_prices_customer_and_address_and_plan_returns_without_moving_stock_or_creating_debt()
    {
        var (customer, product, details) = await Setup("SNAPSHOT-PEDIDO");
        details = details with { PaymentTiming = "later", Items = [details.Items[0], new(product.Id, "full_container", 1, 0, product.Version), new(product.Id, "empty_container", 1, 0, product.Version)] };
        var order = await Create(details); Assert.Equal(90m, order.Total); Assert.Equal("pending", order.Status); Assert.Equal(3, order.Items.Length);
        Assert.Equal("PORTÃO AZUL", order.Notes); Assert.Equal(1, order.Items[0].CollectNowQuantity); Assert.Equal(1, order.Items[0].DeferredContainerQuantity);
        Assert.Contains("sem recolher", order.Items[1].Instruction); Assert.Contains("vazio(s)", order.Items[2].Instruction);
        var changed = await fixture.OwnerA.PutAsJsonAsync(Root + "/products/" + product.Id, new UpdateProductRequest(product.Code, "Nome novo", 12m, 40m, 30m, true, product.Version)); changed.EnsureSuccessStatusCode();
        var updatedProduct = (await changed.Content.ReadFromJsonAsync<ProductResponse>())!;
        var renamed = await fixture.OwnerA.PutAsJsonAsync(Root + "/customers/" + customer.Id, new UpdateCustomerRequest("Cliente novo", customer.PhoneNumber,
            customer.Addresses.Select(a => new CustomerAddressRequest(a.Id, a.Label, a.AddressDetails with { Number = "99" }, a.IsPrimary)).ToArray(), true, customer.Version)); renamed.EnsureSuccessStatusCode();
        var saved = (await fixture.OwnerA.GetFromJsonAsync<OrderResponse>(Root + "/orders/" + order.Id))!;
        Assert.Equal(90m, saved.Total); Assert.Equal("10", saved.Address.AddressDetails.Number); Assert.Equal(customer.Name, saved.CustomerName); Assert.Equal(product.Name, saved.Items[0].ProductName);
        var stock = (await fixture.OwnerA.GetFromJsonAsync<StockBalanceResponse>($"{Root}/inventory/balances/{product.Id}?unitId={details.UnitId}"))!;
        Assert.Equal(0, stock.FullQuantity); Assert.Equal(0, stock.EmptyQuantity); Assert.Equal(0, stock.Version);
        Assert.Empty((await fixture.OwnerA.GetFromJsonAsync<ContainerDebtPage>($"{Root}/customers/{customer.Id}/containers?unitId={details.UnitId}"))!.Items);
        var stale = new UpdateOrderRequest(Guid.NewGuid(), order.Version, details);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PutAsJsonAsync(Root + "/orders/" + order.Id, stale)).StatusCode);
        var edited = await Read(await fixture.OwnerA.PutAsJsonAsync(Root + "/orders/" + order.Id, stale with { Details = details with { Items = details.Items.Select(i => i with { ExpectedProductVersion = updatedProduct.Version }).ToArray() } }), HttpStatusCode.OK);
        Assert.Equal(94m, edited.Total); Assert.Equal("99", edited.Address.AddressDetails.Number); Assert.Equal("CLIENTE NOVO", edited.CustomerName); Assert.Equal(2, edited.Version);
        var events = (await fixture.OwnerA.GetFromJsonAsync<OrderEventPage>(Root + $"/orders/{order.Id}/events"))!;
        Assert.Equal(2, events.Total); Assert.Equal(90m, events.Items[1].Snapshot.Total); Assert.Equal("10", events.Items[1].Snapshot.Address.AddressDetails.Number);
        Assert.Equal(94m, events.Items[0].Snapshot.Total); Assert.False(string.IsNullOrWhiteSpace(events.Items[0].ActorName));
    }

    [Fact]
    public async Task Create_update_and_cancel_retries_are_idempotent_and_cancelled_orders_cannot_change()
    {
        var (_, _, details) = await Setup("RETRY-PEDIDO"); var request = new CreateOrderRequest(Guid.NewGuid(), details);
        var order = await Read(await fixture.OwnerA.PostAsJsonAsync(Root + "/orders", request));
        var replay = await Read(await fixture.OwnerA.PostAsJsonAsync(Root + "/orders", request), HttpStatusCode.OK); Assert.Equal(order.Id, replay.Id); Assert.Equal(order.Number, replay.Number);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(Root + "/orders", request with { Details = details with { Notes = "Diferente" } })).StatusCode);
        var update = new UpdateOrderRequest(Guid.NewGuid(), order.Version, details with { Items = [details.Items[0] with { Quantity = 3 }] });
        var edited = await Read(await fixture.OwnerA.PutAsJsonAsync(Root + "/orders/" + order.Id, update), HttpStatusCode.OK); Assert.Equal(30m, edited.Total);
        replay = await Read(await fixture.OwnerA.PutAsJsonAsync(Root + "/orders/" + order.Id, update), HttpStatusCode.OK); Assert.Equal(edited.Version, replay.Version);
        var cancel = new CancelOrderRequest(Guid.NewGuid(), edited.Version, " Cliente desistiu ");
        var cancelled = await Read(await fixture.OwnerA.PostAsJsonAsync(Root + $"/orders/{order.Id}/cancel", cancel), HttpStatusCode.OK);
        Assert.Equal("cancelled", cancelled.Status); Assert.Equal("CLIENTE DESISTIU", cancelled.CancellationReason); Assert.NotNull(cancelled.CancelledAt);
        replay = await Read(await fixture.OwnerA.PostAsJsonAsync(Root + $"/orders/{order.Id}/cancel", cancel), HttpStatusCode.OK); Assert.Equal(cancelled.Version, replay.Version);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(Root + $"/orders/{order.Id}/cancel", cancel with { OperationId = Guid.NewGuid(), ExpectedVersion = cancelled.Version })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PutAsJsonAsync(Root + "/orders/" + order.Id, update with { OperationId = Guid.NewGuid(), ExpectedVersion = cancelled.Version })).StatusCode);
        Assert.Equal(3, (await fixture.OwnerA.GetFromJsonAsync<OrderEventPage>(Root + $"/orders/{order.Id}/events"))!.Total);
    }

    [Fact]
    public async Task Validation_checks_current_authorizations_modes_quantities_addresses_and_total()
    {
        var (customer, product, details) = await Setup("VALIDA-PEDIDO", authorized: false);
        foreach (var invalid in new[] { details with { Items = [] }, details with { Items = [details.Items[0], details.Items[0]] }, details with { Source = "invalid" }, details with { Items = [details.Items[0] with { Quantity = 0 }] }, details with { Items = [details.Items[0] with { DeferredContainerQuantity = 3 }] }, details with { Items = [details.Items[0] with { Mode = "full_container", DeferredContainerQuantity = 1 }] } })
            Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(), invalid))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(), details with { PaymentTiming = "later" }))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(), details with { Items = [details.Items[0] with { DeferredContainerQuantity = 1 }] }))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(), details with { CustomerAddressId = Guid.NewGuid() }))).StatusCode);
        var other = await Setup("OUTRO-PEDIDO");
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(), details with { CustomerAddressId = other.Customer.Addresses[0].Id }))).StatusCode);
        (await fixture.OwnerA.PutAsJsonAsync(Root + "/products/" + product.Id, new UpdateProductRequest(product.Code, product.Name, 9999999999.99m, null, null, true, product.Version))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(), details with { Items = [details.Items[0] with { ExpectedProductVersion = product.Version + 1 }] }))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(), details with { Items = [details.Items[0] with { ExpectedProductVersion = product.Version + 1, Mode = "empty_container" }] }))).StatusCode);
        using var cookie = await fixture.LoginAsync("owner-a@test.invalid", cookies: true);
        Assert.Equal(HttpStatusCode.BadRequest, (await cookie.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(), details))).StatusCode);
        Assert.False(customer.AllowPayLater);
    }

    [Fact]
    public async Task Roles_and_branch_scope_apply_to_list_details_history_and_all_mutations()
    {
        var (_, _, details) = await Setup("ESCOPO-PEDIDO"); var order = await Create(details);
        var second = (await (await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("Outra filial pedidos", "Rua"))).Content.ReadFromJsonAsync<UnitResponse>())!;
        var other = await Create(details with { UnitId = second.Id });
        var person = await fixture.NewUserAsync(); using var client = person.Client;
        var roles = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!;
        var link = (await (await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(person.Id, roles.Single(r => r.Name == "Atendente").Id, false, [details.UnitId]))).Content.ReadFromJsonAsync<MemberResponse>())!;
        (await client.GetAsync(Root + "/orders/" + order.Id)).EnsureSuccessStatusCode();
        await Read(await client.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(), details)));
        foreach (var path in new[] { $"/orders?unitId={second.Id}", "/orders/" + other.Id, $"/orders/{other.Id}/events" }) Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Root + path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(Root + $"/orders/{other.Id}/cancel", new CancelOrderRequest(Guid.NewGuid(), 1, "Não permitido"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(), details with { UnitId = second.Id }))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PutAsJsonAsync(Root + "/orders/" + order.Id, new UpdateOrderRequest(Guid.NewGuid(), order.Version, details with { UnitId = second.Id }))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.GetAsync(Root + "/orders/" + order.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.Platform.GetAsync(Root + "/orders/" + order.Id)).StatusCode);
        (await fixture.OwnerA.PutAsJsonAsync(Root + "/members/" + link.Id, new UpdateMemberRequest("Entregador", roles.Single(r => r.Name == "Entregador").Id, false, [details.UnitId], link.Version))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Root + "/orders/" + order.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(), details))).StatusCode);
    }

    [Fact]
    public async Task Numbering_retries_and_competing_edits_are_safe_across_connections()
    {
        var f = new AccessFixture { PoolSize = 4 }; await f.InitializeAsync();
        try
        {
            var (_, _, details) = await Setup("PARALELO-PEDIDO", f); var root = $"/api/v1/tenants/{f.CompanyA.Id}/orders";
            var request = new CreateOrderRequest(Guid.NewGuid(), details);
            var replies = await Task.WhenAll(f.OwnerA.PostAsJsonAsync(root, request), f.OwnerA.PostAsJsonAsync(root, request));
            Assert.All(replies, r => Assert.True(r.IsSuccessStatusCode)); Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Created);
            var order = (await replies[0].Content.ReadFromJsonAsync<OrderResponse>())!;
            replies = await Task.WhenAll(f.OwnerA.PostAsJsonAsync(root, request with { OperationId = Guid.NewGuid() }), f.OwnerA.PostAsJsonAsync(root, request with { OperationId = Guid.NewGuid() }));
            var a = await Read(replies[0]); var b = await Read(replies[1]); Assert.NotEqual(a.Number, b.Number); Assert.Equal(1, Math.Abs(a.Number - b.Number));
            var update = new UpdateOrderRequest(Guid.NewGuid(), order.Version, details with { Notes = "Alteração A" });
            replies = await Task.WhenAll(f.OwnerA.PutAsJsonAsync(root + "/" + order.Id, update), f.OwnerA.PutAsJsonAsync(root + "/" + order.Id, update with { OperationId = Guid.NewGuid(), Details = details with { Notes = "Alteração B" } }));
            Assert.Single(replies, r => r.StatusCode == HttpStatusCode.OK); Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Conflict);
            Assert.Equal(2, (await f.OwnerA.GetFromJsonAsync<OrderResponse>(root + "/" + order.Id))!.Version);
        }
        finally { await f.DisposeAsync(); }
    }

    [Fact]
    public async Task Numbering_does_not_deadlock_with_concurrent_catalog_audit_foreign_keys()
    {
        var f = new AccessFixture { PoolSize = 4 }; await f.InitializeAsync();
        try
        {
            var (_, product, details) = await Setup("LOCK-PEDIDO", f);
            await using var connection = new NpgsqlConnection(f.RuntimeConnection); await connection.OpenAsync();
            await using var tx = await connection.BeginTransactionAsync();
            var held = new NpgsqlCommand("SELECT set_config('app.tenant_id',@tenant,true); SELECT 1 FROM catalog_products WHERE id=@id FOR UPDATE", connection);
            held.Parameters.AddWithValue("tenant", f.CompanyA.Id.ToString()); held.Parameters.AddWithValue("id", product.Id); await held.ExecuteNonQueryAsync();
            var pending = f.OwnerA.PostAsJsonAsync($"/api/v1/tenants/{f.CompanyA.Id}/orders", new CreateOrderRequest(Guid.NewGuid(), details));
            await using var probe = new NpgsqlConnection(f.RuntimeConnection); await probe.OpenAsync();
            var waiting = false;
            for (var attempt = 0; attempt < 100 && !waiting; attempt++)
            {
                waiting = (bool)(await new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM pg_stat_activity WHERE datname=current_database() AND usename=current_user AND pid<>pg_backend_pid() AND wait_event_type='Lock' AND query LIKE '%catalog_products%')", probe).ExecuteScalarAsync())!;
                if (!waiting) await Task.Delay(20);
            }
            Assert.True(waiting, "O pedido deve aguardar o produto enquanto mantém a exclusividade da numeração.");
            var audit = new NpgsqlCommand("INSERT INTO audit_events (id,tenant_id,actor_user_id,entity_id,action,occurred_at) VALUES (@id,@tenant,@actor,@product,'test.catalog.audit',now())", connection) { CommandTimeout = 5 };
            audit.Parameters.AddWithValue("id", Guid.NewGuid()); audit.Parameters.AddWithValue("tenant", f.CompanyA.Id); audit.Parameters.AddWithValue("actor", f.UserA); audit.Parameters.AddWithValue("product", product.Id);
            await audit.ExecuteNonQueryAsync(); await tx.CommitAsync();
            await Read(await pending.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally { await f.DisposeAsync(); }
    }

    [Fact]
    public async Task Lists_search_and_page_on_the_server_and_keep_cancelled_orders_in_history()
    {
        var (_, _, details) = await Setup("PAGINACAO-PEDIDO");
        for (var i = 0; i < 21; i++) await Create(details);
        var url = Root + $"/orders?unitId={details.UnitId}&search=PAGINACAO-PEDIDO";
        var list = (await fixture.OwnerA.GetFromJsonAsync<OrderPage>(url))!; Assert.Equal(21, list.Total); Assert.Equal(20, list.Items.Length);
        Assert.Single((await fixture.OwnerA.GetFromJsonAsync<OrderPage>(url + "&page=2"))!.Items);
        var order = list.Items[0];
        await Read(await fixture.OwnerA.PostAsJsonAsync(Root + $"/orders/{order.Id}/cancel", new CancelOrderRequest(Guid.NewGuid(), order.Version, "Cancelamento teste")), HttpStatusCode.OK);
        Assert.Single((await fixture.OwnerA.GetFromJsonAsync<OrderPage>(url + "&status=cancelled"))!.Items);
        var search = (await fixture.OwnerA.GetFromJsonAsync<OrderPage>(Root + $"/orders?unitId={details.UnitId}&search=%23{order.Number}"))!; Assert.Single(search.Items);
        Assert.Empty((await fixture.OwnerA.GetFromJsonAsync<OrderPage>(Root + $"/orders?unitId={details.UnitId}&search=%2399997777"))!.Items);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.GetAsync(url + "&page=0")).StatusCode);
    }

    [Fact]
    public async Task Database_rls_and_history_protection_reject_cross_tenant_keys_and_mutating_revisions()
    {
        var (_, _, details) = await Setup("SQL-PEDIDO"); var order = await Create(details);
        await using var connection = new NpgsqlConnection(fixture.RuntimeConnection); await connection.OpenAsync();
        foreach (var table in new[] { "orders", "order_items", "order_events" }) Assert.Equal(0L, await new NpgsqlCommand($"SELECT count(*) FROM {table}", connection).ExecuteScalarAsync());
        foreach (var sql in new[] { "UPDATE order_events SET kind='updated'", "DELETE FROM order_events", "UPDATE orders SET number=number+1000,version=version+1", "DELETE FROM orders", "UPDATE order_items SET quantity=0" })
        {
            await using var tx = await connection.BeginTransactionAsync(); var set = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenant, true)", connection); set.Parameters.AddWithValue("tenant", fixture.CompanyA.Id.ToString()); await set.ExecuteNonQueryAsync();
            Assert.Equal(PostgresErrorCodes.CheckViolation, (await Assert.ThrowsAsync<PostgresException>(() => new NpgsqlCommand(sql, connection).ExecuteNonQueryAsync())).SqlState); await tx.RollbackAsync();
        }
        await using (var tx = await connection.BeginTransactionAsync())
        {
            var set = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenant, true)", connection); set.Parameters.AddWithValue("tenant", fixture.CompanyA.Id.ToString()); await set.ExecuteNonQueryAsync();
            var insert = new NpgsqlCommand("INSERT INTO order_items (tenant_id,id,order_id,product_id,position,product_name,product_code,product_version,mode,quantity,deferred_container_quantity,unit_price,line_total) VALUES (@tenant,@id,@order,@product,1,'TESTE','TESTE',1,'exchange',1,0,1,1)", connection);
            insert.Parameters.AddWithValue("tenant", fixture.CompanyA.Id); insert.Parameters.AddWithValue("id", Guid.NewGuid()); insert.Parameters.AddWithValue("order", order.Id); insert.Parameters.AddWithValue("product", Guid.NewGuid());
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, (await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync())).SqlState); await tx.RollbackAsync();
        }
    }
}
