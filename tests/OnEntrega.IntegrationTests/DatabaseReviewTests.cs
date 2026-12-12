using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.IntegrationTests;

public sealed class DatabaseReviewTests(AccessFixture fixture) : IClassFixture<AccessFixture>
{
    private static CustomerAddressRequest Address(string label, bool primary = true) =>
        new(null, label, new("01001000", "Praça da Sé", "10", "Sé", "São Paulo", "SP"), primary);
    private static UpdateCustomerRequest Edit(CustomerResponse c, string primary) =>
        new(c.Name, c.PhoneNumber, [Address(primary)], c.IsActive, c.Version);
    private static async Task<T> Read<T>(HttpResponseMessage reply)
    {
        using (reply) { reply.EnsureSuccessStatusCode(); return (await reply.Content.ReadFromJsonAsync<T>())!; }
    }
    private static async Task<(CustomerResponse Customer, OrderResponse Order)> Setup(HttpClient client, TenantResponse company)
    {
        var root = $"/api/v1/tenants/{company.Id}";
        var customer = await Read<CustomerResponse>(await client.PostAsJsonAsync(root + "/customers",
            new CreateCustomerRequest("Cliente banco", "41999998888", [Address("Casa"), Address("Trabalho", false)])));
        var product = await Read<ProductResponse>(await client.PostAsJsonAsync(root + "/products",
            new CreateProductRequest("DB-" + Guid.NewGuid().ToString("N"), "Produto banco", 10m, 40m, 30m)));
        var order = await Read<OrderResponse>(await client.PostAsJsonAsync(root + "/orders",
            new CreateOrderRequest(Guid.NewGuid(), Details(company, customer, product))));
        return (customer, order);
    }
    private static OrderDetailsRequest Details(TenantResponse company, CustomerResponse c, ProductResponse p) =>
        new(company.InitialUnitId, c.Id, c.Addresses.Single(a => a.IsPrimary).Id, "phone", "on_delivery", "cash", [new(p.Id, "exchange", 1, 0, p.Version)]);
    private string A => $"/api/v1/tenants/{fixture.CompanyA.Id}";
    private string AdminConnection => new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ONENTREGA_TEST_ADMIN_CS")!)
        { Database = new NpgsqlConnectionStringBuilder(fixture.RuntimeConnection).Database }.ConnectionString;

    [Theory]
    [InlineData("exchange_price")]
    [InlineData("full_container_price")]
    [InlineData("empty_container_price")]
    public async Task Catalog_constraints_reject_nonfinite_prices_even_with_direct_SQL(string column)
    {
        // Column names come only from this fixed test data, never from a request.
        Assert.Contains(column, new[] { "exchange_price", "full_container_price", "empty_container_price" });
        var (_, order) = await Setup(fixture.OwnerA, fixture.CompanyA);
        await using var connection = new NpgsqlConnection(fixture.RuntimeConnection);
        await connection.OpenAsync();
        await using var tx = await connection.BeginTransactionAsync();
        await using (var scope = new NpgsqlCommand("SELECT set_config('app.tenant_id',@tenant,true)", connection))
        { scope.Parameters.AddWithValue("tenant", fixture.CompanyA.Id.ToString()); await scope.ExecuteNonQueryAsync(); }
        await using var command = new NpgsqlCommand($"UPDATE catalog_products SET {column}='NaN'::numeric WHERE tenant_id=@tenant AND id=@product", connection);
        command.Parameters.AddWithValue("tenant", fixture.CompanyA.Id);
        command.Parameters.AddWithValue("product", order.Items[0].ProductId);
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        Assert.Equal("ck_catalog_prices_finite", error.ConstraintName);
        await tx.RollbackAsync();
    }

    [Fact]
    public async Task Database_constraints_reject_duplicate_primary_positions_foreign_customer_address_and_invalid_history()
    {
        var (customer, order) = await Setup(fixture.OwnerA, fixture.CompanyA);
        var other = await Read<CustomerResponse>(await fixture.OwnerA.PostAsJsonAsync(A + "/customers",
            new CreateCustomerRequest("Outro cliente", "41988887777", [Address("Outra casa")])));
        await using var connection = new NpgsqlConnection(fixture.RuntimeConnection);
        await connection.OpenAsync(); await using var tx = await connection.BeginTransactionAsync();
        await using (var select = new NpgsqlCommand("SELECT set_config('app.tenant_id',@tenant,true)", connection))
        { select.Parameters.AddWithValue("tenant", fixture.CompanyA.Id.ToString()); await select.ExecuteNonQueryAsync(); }
        async Task Reject(string sql, string state, string constraint)
        {
            await new NpgsqlCommand("SAVEPOINT review_probe", connection).ExecuteNonQueryAsync();
            await using var command = new NpgsqlCommand(sql, connection);
            command.Parameters.AddWithValue("tenant", fixture.CompanyA.Id);
            command.Parameters.AddWithValue("customer", customer.Id);
            command.Parameters.AddWithValue("order", order.Id);
            command.Parameters.AddWithValue("address", other.Addresses[0].Id);
            var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
            Assert.Equal(state, error.SqlState); Assert.StartsWith(constraint, error.ConstraintName);
            await new NpgsqlCommand("ROLLBACK TO SAVEPOINT review_probe", connection).ExecuteNonQueryAsync();
        }
        await Reject("UPDATE customer_addresses SET is_primary=true WHERE tenant_id=@tenant AND customer_id=@customer AND NOT is_primary",
            PostgresErrorCodes.UniqueViolation, "ux_customer_addresses_primary");
        await Reject("UPDATE customer_addresses SET is_active=false WHERE tenant_id=@tenant AND customer_id=@customer AND is_primary",
            PostgresErrorCodes.CheckViolation, "ck_customer_address_primary_active");
        await Reject("UPDATE orders SET customer_address_id=@address,version=version+1 WHERE tenant_id=@tenant AND id=@order",
            PostgresErrorCodes.ForeignKeyViolation, "FK_orders_customer_addresses_tenant_id_customer_id");
        await Reject("""
            INSERT INTO order_items(tenant_id,id,order_id,product_id,position,product_name,product_code,product_version,mode,quantity,deferred_container_quantity,unit_price,line_total)
            SELECT tenant_id,gen_random_uuid(),order_id,product_id,position,product_name,product_code,product_version,'empty_container',quantity,0,unit_price,line_total
            FROM order_items WHERE tenant_id=@tenant AND order_id=@order
            """, PostgresErrorCodes.UniqueViolation, "IX_order_items_tenant_id_order_id_position");
        await Reject("""
            INSERT INTO order_events(tenant_id,id,order_id,version,kind,actor_membership_id,actor_name,request_hash,snapshot_json,occurred_at)
            SELECT tenant_id,gen_random_uuid(),order_id,version+1,'updated',actor_membership_id,actor_name,request_hash,'{}'::jsonb,occurred_at
            FROM order_events WHERE tenant_id=@tenant AND order_id=@order
            """,
            PostgresErrorCodes.CheckViolation, "ck_order_event_snapshot");
        await Reject("""
            INSERT INTO order_events(tenant_id,id,order_id,version,kind,actor_membership_id,actor_name,request_hash,snapshot_json,occurred_at)
            SELECT tenant_id,gen_random_uuid(),order_id,version+1,'updated',actor_membership_id,actor_name,request_hash,jsonb_set(snapshot_json,'{version}','999'),occurred_at
            FROM order_events WHERE tenant_id=@tenant AND order_id=@order
            """,
            PostgresErrorCodes.CheckViolation, "ck_order_event_snapshot");
        await tx.RollbackAsync();
    }

    [Fact]
    public async Task Summary_history_avoids_snapshots_and_preserves_full_history_and_idempotent_replay()
    {
        var (_, order) = await Setup(fixture.OwnerA, fixture.CompanyA);
        var root = A + "/orders/" + order.Id;
        using var full = await fixture.OwnerA.GetAsync(root + "/events"); full.EnsureSuccessStatusCode();
        using var summary = await fixture.OwnerA.GetAsync(root + "/events?summaryOnly=true"); summary.EnsureSuccessStatusCode();
        var fullBytes = await full.Content.ReadAsByteArrayAsync(); var summaryBytes = await summary.Content.ReadAsByteArrayAsync();
        using var document = JsonDocument.Parse(summaryBytes);
        Assert.False(document.RootElement.GetProperty("items")[0].TryGetProperty("snapshot", out _));
        var shortPage = JsonSerializer.Deserialize<OrderEventSummaryPage>(summaryBytes, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var fullPage = JsonSerializer.Deserialize<OrderEventPage>(fullBytes, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(fullPage.Total, shortPage.Total); Assert.Equal(fullPage.Items[0].Version, shortPage.Items[0].Version);
        Assert.Equal(fullPage.Items[0].ActorName, shortPage.Items[0].ActorName); Assert.True(summaryBytes.Length < fullBytes.Length / 2);
        Assert.Equal(order.Total, fullPage.Items[0].Snapshot.Total);
        var cancel = new CancelOrderRequest(Guid.NewGuid(), order.Version, "Teste resumo");
        var cancelled = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(root + "/cancel", cancel));
        var replay = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(root + "/cancel", cancel));
        Assert.Equal(cancelled.Version, replay.Version);
        Assert.Equal("cancelled", cancelled.Status);
        var historic = (await fixture.OwnerA.GetFromJsonAsync<OrderEventPage>(root + "/events"))!;
        Assert.Equal("pending", historic.Items.Single(e => e.Kind == "created").Snapshot.Status);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.GetAsync(root + "/events?summaryOnly=true")).StatusCode);
    }

    [Fact]
    public async Task Concurrent_customer_edits_keep_exactly_one_primary_and_rollback_the_stale_writer()
    {
        var f = new AccessFixture { PoolSize = 8 }; await f.InitializeAsync();
        try
        {
            var (customer, _) = await Setup(f.OwnerA, f.CompanyA);
            var root = $"/api/v1/tenants/{f.CompanyA.Id}/customers/{customer.Id}";
            var replies = await Task.WhenAll(f.OwnerA.PutAsJsonAsync(root, Edit(customer, "Primeiro endereço")),
                f.OwnerA.PutAsJsonAsync(root, Edit(customer, "Segundo endereço")));
            Assert.Single(replies, r => r.StatusCode == HttpStatusCode.OK);
            Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Conflict);
            var current = (await f.OwnerA.GetFromJsonAsync<CustomerResponse>(root))!;
            Assert.Equal(customer.Version + 1, current.Version); Assert.Single(current.Addresses); Assert.True(current.Addresses[0].IsPrimary);
            foreach (var reply in replies) reply.Dispose();
        }
        finally { await f.DisposeAsync(); }
    }

    [Fact]
    public async Task Multiple_companies_create_orders_concurrently_with_independent_unique_numbers()
    {
        var f = new AccessFixture { PoolSize = 8 }; await f.InitializeAsync();
        try
        {
            async Task<OrderResponse[]> Batch(HttpClient client, TenantResponse company)
            {
                var (customer, order) = await Setup(client, company);
                var product = (await client.GetFromJsonAsync<ProductResponse>($"/api/v1/tenants/{company.Id}/products/{order.Items[0].ProductId}"))!;
                return await Task.WhenAll(Enumerable.Range(0, 12).Select(async _ => await Read<OrderResponse>(await client.PostAsJsonAsync(
                    $"/api/v1/tenants/{company.Id}/orders", new CreateOrderRequest(Guid.NewGuid(), Details(company, customer, product))))));
            }
            var companies = await Task.WhenAll(Batch(f.OwnerA, f.CompanyA), Batch(f.OwnerB, f.CompanyB));
            foreach (var orders in companies)
            {
                Assert.Equal(12, orders.Select(o => o.Number).Distinct().Count());
                Assert.Equal(Enumerable.Range(2, 12).Select(n => (long)n), orders.Select(o => o.Number).Order());
            }
            Assert.All(companies[0], o => Assert.Equal(f.CompanyA.InitialUnitId, o.UnitId));
            Assert.All(companies[1], o => Assert.Equal(f.CompanyB.InitialUnitId, o.UnitId));
        }
        finally { await f.DisposeAsync(); }
    }

    [Fact]
    public async Task Tenant_filters_and_foreign_keys_have_valid_unfiltered_btree_index_prefixes()
    {
        await using var connection = new NpgsqlConnection(AdminConnection);
        await connection.OpenAsync();
        var missingForeignKeys = await new NpgsqlCommand("""
            SELECT count(*) FROM pg_constraint c JOIN pg_namespace n ON n.oid=c.connamespace
            WHERE n.nspname='public' AND c.contype='f' AND NOT EXISTS (
                SELECT 1 FROM pg_index i JOIN pg_class x ON x.oid=i.indexrelid JOIN pg_am a ON a.oid=x.relam
                WHERE i.indrelid=c.conrelid AND i.indisvalid AND i.indisready AND i.indpred IS NULL AND a.amname='btree'
                    AND (i.indkey::smallint[])[0:cardinality(c.conkey)-1] @> c.conkey)
            """, connection).ExecuteScalarAsync();
        Assert.Equal(0L, missingForeignKeys);
        var missingTenants = await new NpgsqlCommand("""
            SELECT count(*) FROM pg_class t JOIN pg_namespace n ON n.oid=t.relnamespace
            JOIN pg_attribute column_info ON column_info.attrelid=t.oid AND column_info.attname='tenant_id' AND NOT column_info.attisdropped
            WHERE n.nspname='public' AND t.relkind='r' AND NOT EXISTS (
                SELECT 1 FROM pg_index i JOIN pg_class x ON x.oid=i.indexrelid JOIN pg_am a ON a.oid=x.relam
                WHERE i.indrelid=t.oid AND i.indisvalid AND i.indisready AND i.indpred IS NULL
                    AND a.amname='btree' AND i.indkey[0]=column_info.attnum)
            """, connection).ExecuteScalarAsync();
        Assert.Equal(0L, missingTenants);
        Assert.Equal(1L, await new NpgsqlCommand("SELECT count(*) FROM pg_statistic_ext WHERE stxname='st_orders_scope'", connection).ExecuteScalarAsync());
        Assert.Equal(0L, await new NpgsqlCommand("SELECT count(*) FROM pg_constraint WHERE connamespace='public'::regnamespace AND (NOT convalidated OR NOT conenforced)", connection).ExecuteScalarAsync());
        Assert.Equal(0L, await new NpgsqlCommand("""
            SELECT count(*) FROM pg_index i JOIN pg_class t ON t.oid=i.indrelid
            WHERE t.relnamespace='public'::regnamespace AND (NOT i.indisvalid OR NOT i.indisready)
            """, connection).ExecuteScalarAsync());
    }

    [Fact]
    public async Task Migration_can_rollback_and_reapply_without_losing_orders_addresses_or_snapshots()
    {
        var (customer, order) = await Setup(fixture.OwnerA, fixture.CompanyA);
        await using var admin = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(AdminConnection).Options, new TenantContext());
        var migrator = admin.GetService<IMigrator>();
        await migrator.MigrateAsync("20261125232613_OrderQueue");
        await migrator.MigrateAsync();
        var preserved = (await fixture.OwnerA.GetFromJsonAsync<OrderResponse>(A + "/orders/" + order.Id))!;
        Assert.Equal(customer.Id, preserved.CustomerId); Assert.Equal(order.CustomerAddressId, preserved.CustomerAddressId);
        var history = (await fixture.OwnerA.GetFromJsonAsync<OrderEventPage>(A + $"/orders/{order.Id}/events"))!;
        Assert.Equal(order.Total, history.Items[0].Snapshot.Total);
        await DatabaseSafety.VerifyRuntimeRoleAsync(fixture.RuntimeConnection);
    }
}
