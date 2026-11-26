using System.Net;
using System.Net.Http.Json;
using Npgsql;
using OnEntrega.Contracts.V1;

namespace OnEntrega.IntegrationTests;

public sealed class InventoryTests(AccessFixture fixture) : IClassFixture<AccessFixture>
{
    private string Root => $"/api/v1/tenants/{fixture.CompanyA.Id}";
    private string Stock => Root + "/inventory";
    private async Task<ProductResponse> Product(string code, HttpClient? client = null, string? root = null)
    {
        var response = await (client ?? fixture.OwnerA).PostAsJsonAsync((root ?? Root) + "/products", new CreateProductRequest(code, code, 10m, null, null));
        response.EnsureSuccessStatusCode(); return (await response.Content.ReadFromJsonAsync<ProductResponse>())!;
    }
    private CreateStockMovementRequest Move(Guid product, string kind = "entry", int full = 10, int empty = 2, long version = 0) =>
        new(Guid.NewGuid(), fixture.CompanyA.InitialUnitId, product, kind, full, empty, " Motivo de teste ", version);
    private async Task<StockBalanceResponse> Balance(Guid product, Guid? unit = null) =>
        (await fixture.OwnerA.GetFromJsonAsync<StockBalanceResponse>($"{Stock}/balances/{product}?unitId={unit ?? fixture.CompanyA.InitialUnitId}"))!;

    [Fact]
    public async Task Entry_exit_and_physical_count_keep_full_and_empty_separate_and_preserve_the_ledger()
    {
        var product = await Product("MOVIMENTOS"); var initial = await Balance(product.Id);
        Assert.Equal(0, initial.FullQuantity); Assert.Equal(0, initial.EmptyQuantity); Assert.Equal(0, initial.Version);
        (await fixture.OwnerA.PostAsJsonAsync(Stock + "/movements", Move(product.Id))).EnsureSuccessStatusCode();
        (await fixture.OwnerA.PostAsJsonAsync(Stock + "/movements", Move(product.Id, "exit", 3, 1, 1))).EnsureSuccessStatusCode();
        (await fixture.OwnerA.PostAsJsonAsync(Stock + "/movements", Move(product.Id, "count", 5, 4, 2))).EnsureSuccessStatusCode();
        var balance = await Balance(product.Id); Assert.Equal(5, balance.FullQuantity); Assert.Equal(4, balance.EmptyQuantity); Assert.Equal(3, balance.Version);
        var history = (await fixture.OwnerA.GetFromJsonAsync<StockMovementPage>($"{Stock}/movements?unitId={fixture.CompanyA.InitialUnitId}&productId={product.Id}"))!;
        Assert.Equal(3, history.Total); Assert.Equal("count", history.Items[0].Kind); Assert.Equal(-2, history.Items[0].FullDelta); Assert.Equal(3, history.Items[0].EmptyDelta);
        Assert.All(history.Items, m => { Assert.Equal("MOTIVO DE TESTE", m.Reason); Assert.False(string.IsNullOrWhiteSpace(m.ActorName)); });
        Assert.Equal(2, (await fixture.OwnerA.GetFromJsonAsync<StockMovementPage>($"{Stock}/movements?unitId={fixture.CompanyA.InitialUnitId}&productId={product.Id}&pageSize=2"))!.Items.Length);
        var second = (await (await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("Outra base", "Rua de teste"))).Content.ReadFromJsonAsync<UnitResponse>())!;
        Assert.Equal(0, (await Balance(product.Id, second.Id)).FullQuantity);
        Assert.Equal(3, (await Balance(product.Id)).Version);
    }

    [Fact]
    public async Task Invalid_or_stale_writes_never_change_balance_and_inactive_products_can_be_counted()
    {
        var product = await Product("VALIDACAO"); var request = Move(product.Id);
        foreach (var invalid in new[] { request with { FullQuantity = -1 }, request with { Kind = "unknown" }, request with { Reason = " " }, request with { OperationId = Guid.Empty }, request with { FullQuantity = 0, EmptyQuantity = 0 } })
            Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(Stock + "/movements", invalid)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(Stock + "/movements", request with { Kind = "exit" })).StatusCode);
        (await fixture.OwnerA.PostAsJsonAsync(Stock + "/movements", request)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(Stock + "/movements", request with { OperationId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(10, (await Balance(product.Id)).FullQuantity); Assert.Equal(1, (await Balance(product.Id)).Version);
        (await fixture.OwnerA.PutAsJsonAsync(Root + "/products/" + product.Id, new UpdateProductRequest(product.Code, product.Name, product.ExchangePrice, null, null, false, product.Version))).EnsureSuccessStatusCode();
        (await fixture.OwnerA.PostAsJsonAsync(Stock + "/movements", Move(product.Id, "count", 0, 0, 1))).EnsureSuccessStatusCode();
        Assert.False((await Balance(product.Id)).ProductIsActive); Assert.Equal(0, (await Balance(product.Id)).FullQuantity);
        (await fixture.OwnerA.PostAsJsonAsync(Stock + "/movements", Move(product.Id, "count", int.MaxValue, 0, 2))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(Stock + "/movements", Move(product.Id, "entry", 1, 0, 3))).StatusCode);
        Assert.Equal(int.MaxValue, (await Balance(product.Id)).FullQuantity);
    }

    [Fact]
    public async Task Retrying_a_committed_operation_returns_it_without_repeating_its_effects()
    {
        var product = await Product("RETRY"); var request = Move(product.Id);
        var first = await fixture.OwnerA.PostAsJsonAsync(Stock + "/movements", request); Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var retry = await fixture.OwnerA.PostAsJsonAsync(Stock + "/movements", request); Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(await first.Content.ReadFromJsonAsync<StockMovementResponse>(), await retry.Content.ReadFromJsonAsync<StockMovementResponse>());
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(Stock + "/movements", request with { FullQuantity = 20 })).StatusCode);
        Assert.Equal(1, (await Balance(product.Id)).Version); Assert.Equal(10, (await Balance(product.Id)).FullQuantity);
        Assert.Equal(1, (await fixture.OwnerA.GetFromJsonAsync<StockMovementPage>($"{Stock}/movements?unitId={request.UnitId}&productId={product.Id}"))!.Total);
    }

    [Fact]
    public async Task Concurrent_first_writes_and_identical_retries_are_serialized_across_connections()
    {
        var parallel = new AccessFixture { PoolSize = 4 }; await parallel.InitializeAsync();
        try
        {
            var root = $"/api/v1/tenants/{parallel.CompanyA.Id}";
            var product = await Product("PARALLEL", parallel.OwnerA, root);
            var request = new CreateStockMovementRequest(Guid.NewGuid(), parallel.CompanyA.InitialUnitId, product.Id, "entry", 10, 0, "Concorrência", 0);
            var replies = await Task.WhenAll(parallel.OwnerA.PostAsJsonAsync(root + "/inventory/movements", request), parallel.OwnerA.PostAsJsonAsync(root + "/inventory/movements", request));
            Assert.Contains(replies, r => r.StatusCode == HttpStatusCode.Created); Assert.All(replies, r => Assert.True(r.IsSuccessStatusCode));
            var balance = (await parallel.OwnerA.GetFromJsonAsync<StockBalanceResponse>($"{root}/inventory/balances/{product.Id}?unitId={request.UnitId}"))!;
            Assert.Equal(10, balance.FullQuantity); Assert.Equal(1, balance.Version);
            var second = request with { OperationId = Guid.NewGuid(), ExpectedVersion = 1 };
            replies = await Task.WhenAll(parallel.OwnerA.PostAsJsonAsync(root + "/inventory/movements", second), parallel.OwnerA.PostAsJsonAsync(root + "/inventory/movements", second with { OperationId = Guid.NewGuid() }));
            Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Created); Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Conflict);
            var otherUnit = (await (await parallel.OwnerA.PostAsJsonAsync(root + "/units", new CreateUnitRequest("Outra base paralela", "Rua teste"))).Content.ReadFromJsonAsync<UnitResponse>())!;
            var otherProduct = await Product("PARALLEL2", parallel.OwnerA, root);
            var crossUnit = request with { OperationId = Guid.NewGuid(), ProductId = otherProduct.Id };
            replies = await Task.WhenAll(parallel.OwnerA.PostAsJsonAsync(root + "/inventory/movements", crossUnit), parallel.OwnerA.PostAsJsonAsync(root + "/inventory/movements", crossUnit with { UnitId = otherUnit.Id }));
            Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Created); Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Conflict);
        }
        finally { await parallel.DisposeAsync(); }
    }

    [Fact]
    public async Task Roles_units_and_tenant_boundaries_are_checked_for_reads_and_writes()
    {
        var product = await Product("ESCOPO"); var request = Move(product.Id); var foreignRoot = $"/api/v1/tenants/{fixture.CompanyB.Id}";
        var foreign = await Product("OUTRA", fixture.OwnerB, foreignRoot);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.PostAsJsonAsync(Stock + "/movements", request with { UnitId = fixture.CompanyB.InitialUnitId })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.PostAsJsonAsync(Stock + "/movements", request with { ProductId = foreign.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.GetAsync($"{Stock}/balances?unitId={fixture.CompanyB.InitialUnitId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.Platform.GetAsync($"{Stock}/balances?unitId={request.UnitId}")).StatusCode);
        var second = (await (await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("Restrita", "Rua"))).Content.ReadFromJsonAsync<UnitResponse>())!;
        var person = await fixture.NewUserAsync(); using var reader = person.Client;
        var roles = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!;
        var link = (await (await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(person.Id, roles.Single(r => r.Name == "Atendente").Id, false, [request.UnitId]))).Content.ReadFromJsonAsync<MemberResponse>())!;
        (await reader.GetAsync($"{Stock}/balances?unitId={request.UnitId}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync(Stock + "/movements", request)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync($"{Stock}/movements?unitId={second.Id}")).StatusCode);
        (await fixture.OwnerA.PutAsJsonAsync(Root + "/members/" + link.Id, new UpdateMemberRequest("Admin de filial", roles.Single(r => r.Name == "Administrador").Id, false, [request.UnitId], link.Version))).EnsureSuccessStatusCode();
        (await reader.PostAsJsonAsync(Stock + "/movements", request)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await reader.PostAsJsonAsync(Stock + "/movements", request with { OperationId = Guid.NewGuid(), UnitId = second.Id })).StatusCode);
    }

    [Fact]
    public async Task Database_rls_composite_keys_and_immutable_history_protect_stock_records()
    {
        var product = await Product("SQL"); var request = Move(product.Id); (await fixture.OwnerA.PostAsJsonAsync(Stock + "/movements", request)).EnsureSuccessStatusCode();
        await using var connection = new NpgsqlConnection(fixture.RuntimeConnection); await connection.OpenAsync();
        Assert.Equal(0L, await new NpgsqlCommand("SELECT count(*) FROM unit_stock_balances", connection).ExecuteScalarAsync());
        Assert.Equal(0L, await new NpgsqlCommand("SELECT count(*) FROM unit_stock_movements", connection).ExecuteScalarAsync());
        foreach (var sql in new[] { "UPDATE unit_stock_movements SET reason='ALTERADO'", "DELETE FROM unit_stock_movements", "UPDATE unit_stock_balances SET full_quantity=-1" })
        {
            await using var tx = await connection.BeginTransactionAsync(); var context = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenant, true)", connection); context.Parameters.AddWithValue("tenant", fixture.CompanyA.Id.ToString()); await context.ExecuteNonQueryAsync();
            Assert.Equal(PostgresErrorCodes.CheckViolation, (await Assert.ThrowsAsync<PostgresException>(() => new NpgsqlCommand(sql, connection).ExecuteNonQueryAsync())).SqlState); await tx.RollbackAsync();
        }
        await using (var tx = await connection.BeginTransactionAsync())
        {
            var context = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenant, true)", connection); context.Parameters.AddWithValue("tenant", fixture.CompanyA.Id.ToString()); await context.ExecuteNonQueryAsync();
            var insert = new NpgsqlCommand("INSERT INTO unit_stock_balances (tenant_id,unit_id,product_id,full_quantity,empty_quantity,version) VALUES (@tenant,@unit,@product,1,0,1)", connection);
            insert.Parameters.AddWithValue("tenant", fixture.CompanyA.Id); insert.Parameters.AddWithValue("unit", fixture.CompanyB.InitialUnitId); insert.Parameters.AddWithValue("product", product.Id);
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, (await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync())).SqlState); await tx.RollbackAsync();
        }
    }

    [Fact]
    public async Task Cookie_writes_require_csrf_and_inactive_units_cannot_receive_new_movements()
    {
        var product = await Product("COOKIE"); using var cookie = await fixture.LoginAsync("owner-a@test.invalid", cookies: true); var request = Move(product.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await cookie.PostAsJsonAsync(Stock + "/movements", request)).StatusCode);
        var csrf = (await cookie.GetFromJsonAsync<AccessFixture.Csrf>("/api/v1/auth/csrf"))!; cookie.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf.Token);
        (await cookie.PostAsJsonAsync(Stock + "/movements", request)).EnsureSuccessStatusCode();
        var unit = (await (await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("Fechada", "Rua"))).Content.ReadFromJsonAsync<UnitResponse>())!;
        await using (var connection = new NpgsqlConnection(fixture.RuntimeConnection))
        {
            await connection.OpenAsync(); await using var tx = await connection.BeginTransactionAsync();
            var command = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenant, true); UPDATE units SET is_active=false WHERE id=@id", connection);
            command.Parameters.AddWithValue("tenant", fixture.CompanyA.Id.ToString()); command.Parameters.AddWithValue("id", unit.Id);
            await command.ExecuteNonQueryAsync(); await tx.CommitAsync();
        }
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(Stock + "/movements", request with { OperationId = Guid.NewGuid(), UnitId = unit.Id })).StatusCode);
    }
}
