using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using OnEntrega.Contracts.V1;
using OnEntrega.Infrastructure.Persistence;
using OnEntrega.Infrastructure.Authentication;

namespace OnEntrega.IntegrationTests;

public sealed class SecurityReviewTests(AccessFixture fixture) : IClassFixture<AccessFixture>
{
    [Fact]
    public async Task Changing_password_immediately_invalidates_previous_bearer_and_cookie_sessions()
    {
        var person = await fixture.NewUserAsync(); using var bearer = person.Client;
        using var scope = fixture.Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var identity = (await users.FindByIdAsync(person.Id.ToString()))!;
        using var cookie = await fixture.LoginAsync(identity.Email!, cookies: true);
        Assert.Equal(HttpStatusCode.OK, (await bearer.GetAsync("/api/v1/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cookie.GetAsync("/api/v1/me")).StatusCode);
        var changed = await bearer.PostAsJsonAsync("/api/v1/auth/manage/info", new {
            oldPassword = "Test-Only-Strong-Password-2026!", newPassword = "Changed-Only-For-Test-2026!" });
        changed.EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await bearer.GetAsync("/api/v1/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await cookie.GetAsync("/api/v1/me")).StatusCode);
    }

    private string A => $"/api/v1/tenants/{fixture.CompanyA.Id}";
    private string B => $"/api/v1/tenants/{fixture.CompanyB.Id}";
    private string RuntimeRole => new NpgsqlConnectionStringBuilder(fixture.RuntimeConnection).Username!;
    private string AdminConnection => new NpgsqlConnectionStringBuilder(
        Environment.GetEnvironmentVariable("ONENTREGA_TEST_ADMIN_CS")!)
        { Database = new NpgsqlConnectionStringBuilder(fixture.RuntimeConnection).Database }.ConnectionString;

    [Theory]
    [InlineData("/units")]
    [InlineData("/customers")]
    [InlineData("/products")]
    [InlineData("/missing-endpoint")]
    public async Task Api_responses_including_errors_disable_caching_and_set_browser_protections(string path)
    {
        using var response = await fixture.OwnerA.GetAsync(A + path);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Contains("frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
    }

    [Fact]
    public async Task Runtime_guard_accepts_limited_role_and_rejects_ownership_of_any_public_table()
    {
        await DatabaseSafety.VerifyRuntimeRoleAsync(fixture.RuntimeConnection);
        await using var admin = new NpgsqlConnection(AdminConnection);
        await admin.OpenAsync();
        await new NpgsqlCommand($"CREATE TABLE public.review_owner_probe(id integer); ALTER TABLE public.review_owner_probe OWNER TO {RuntimeRole}", admin).ExecuteNonQueryAsync();
        try { await Assert.ThrowsAsync<InvalidOperationException>(() => DatabaseSafety.VerifyRuntimeRoleAsync(fixture.RuntimeConnection)); }
        finally { await new NpgsqlCommand("DROP TABLE public.review_owner_probe", admin).ExecuteNonQueryAsync(); }
    }

    [Fact]
    public async Task Runtime_guard_rejects_membership_of_a_role_that_can_bypass_rls()
    {
        var elevated = "review_bypass_" + Guid.NewGuid().ToString("N");
        await using var admin = new NpgsqlConnection(AdminConnection);
        await admin.OpenAsync();
        await new NpgsqlCommand($"CREATE ROLE {elevated} NOLOGIN BYPASSRLS; GRANT {elevated} TO {RuntimeRole}", admin).ExecuteNonQueryAsync();
        try { await Assert.ThrowsAsync<InvalidOperationException>(() => DatabaseSafety.VerifyRuntimeRoleAsync(fixture.RuntimeConnection)); }
        finally { await new NpgsqlCommand($"REVOKE {elevated} FROM {RuntimeRole}; DROP ROLE {elevated}", admin).ExecuteNonQueryAsync(); }
    }

    [Fact]
    public async Task Runtime_guard_rejects_truncate_privileges_which_bypass_rls()
    {
        await using var admin = new NpgsqlConnection(AdminConnection);
        await admin.OpenAsync();
        await new NpgsqlCommand($"GRANT TRUNCATE ON public.units TO {RuntimeRole}", admin).ExecuteNonQueryAsync();
        try { await Assert.ThrowsAsync<InvalidOperationException>(() => DatabaseSafety.VerifyRuntimeRoleAsync(fixture.RuntimeConnection)); }
        finally { await new NpgsqlCommand($"REVOKE TRUNCATE ON public.units FROM {RuntimeRole}", admin).ExecuteNonQueryAsync(); }
    }

    [Fact]
    public async Task Runtime_guard_rejects_a_tenant_table_without_forced_rls()
    {
        await using var admin = new NpgsqlConnection(AdminConnection);
        await admin.OpenAsync();
        await new NpgsqlCommand("CREATE TABLE public.review_tenant_probe(tenant_id uuid); ALTER TABLE public.review_tenant_probe ENABLE ROW LEVEL SECURITY", admin).ExecuteNonQueryAsync();
        try { await Assert.ThrowsAsync<InvalidOperationException>(() => DatabaseSafety.VerifyRuntimeRoleAsync(fixture.RuntimeConnection)); }
        finally { await new NpgsqlCommand("DROP TABLE public.review_tenant_probe", admin).ExecuteNonQueryAsync(); }
    }

    private sealed record Data(CustomerResponse Customer, ProductResponse Product, VehicleResponse Vehicle,
        OrderResponse Order, Guid DebtId);

    private static async Task<T> Created<T>(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<T>())!;
        }
    }

    private async Task<Data> Seed(HttpClient client, TenantResponse company, string suffix)
    {
        var root = $"/api/v1/tenants/{company.Id}";
        var customer = await Created<CustomerResponse>(await client.PostAsJsonAsync(root + "/customers",
            new CreateCustomerRequest("Cliente revisão " + suffix, "41999998888",
                [new(null, "Casa", new("01001000", "Praça da Sé", "10", "Sé", "São Paulo", "SP"), true)],
                AllowPayLater: true, AllowContainerReturnLater: true)));
        var product = await Created<ProductResponse>(await client.PostAsJsonAsync(root + "/products",
            new CreateProductRequest("REV-" + suffix, "Produto revisão " + suffix, 10m, 30m, 20m)));
        var vehicle = await Created<VehicleResponse>(await client.PostAsJsonAsync(root + "/vehicles",
            new CreateVehicleRequest("Veículo revisão " + suffix, "REV1" + suffix + "01", "pickup", company.InitialUnitId)));
        _ = await Created<StockMovementResponse>(await client.PostAsJsonAsync(root + "/inventory/movements",
            new CreateStockMovementRequest(Guid.NewGuid(), company.InitialUnitId, product.Id, "entry", 5, 0, "Carga de revisão", 0)));
        var debt = await Created<ContainerEntryResponse>(await client.PostAsJsonAsync(root + $"/customers/{customer.Id}/containers",
            new CreateContainerDebtRequest(Guid.NewGuid(), company.InitialUnitId, product.Id, 1, "Pendência de revisão")));
        var order = await Created<OrderResponse>(await client.PostAsJsonAsync(root + "/orders",
            new CreateOrderRequest(Guid.NewGuid(), new(company.InitialUnitId, customer.Id, customer.Addresses[0].Id,
                "phone", "on_delivery", "cash", [new(product.Id, "exchange", 1, 0, product.Version)]))));
        return new(customer, product, vehicle, order, debt.DebtId);
    }

    [Fact]
    public async Task Foreign_ids_routes_headers_and_payloads_cannot_cross_company_boundaries()
    {
        var own = await Seed(fixture.OwnerA, fixture.CompanyA, "A");
        var foreign = await Seed(fixture.OwnerB, fixture.CompanyB, "B");
        string[] foreignRoutes = ["/context", "/units", "/roles", "/members", "/customers", "/products", "/vehicles",
            $"/orders?unitId={fixture.CompanyB.InitialUnitId}", $"/orders/{foreign.Order.Id}/events",
            $"/inventory/balances?unitId={fixture.CompanyB.InitialUnitId}",
            $"/customers/{foreign.Customer.Id}/containers?unitId={fixture.CompanyB.InitialUnitId}"];
        foreach (var path in foreignRoutes)
            Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.GetAsync(B + path)).StatusCode);
        string[] foreignIds = [$"/units/{fixture.CompanyB.InitialUnitId}", $"/customers/{foreign.Customer.Id}",
            $"/products/{foreign.Product.Id}", $"/vehicles/{foreign.Vehicle.Id}", $"/orders/{foreign.Order.Id}",
            $"/orders/{foreign.Order.Id}/events", $"/inventory/balances/{foreign.Product.Id}?unitId={fixture.CompanyA.InitialUnitId}",
            $"/customers/{foreign.Customer.Id}/containers?unitId={fixture.CompanyA.InitialUnitId}",
            $"/customers/{own.Customer.Id}/containers/history?unitId={fixture.CompanyB.InitialUnitId}"];
        foreach (var path in foreignIds)
            Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.GetAsync(A + path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.PostAsJsonAsync(A + $"/customers/{own.Customer.Id}/containers/{foreign.DebtId}/returns",
            new ReturnContainersRequest(Guid.NewGuid(), 1, "Tentativa cruzada", 1))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.PostAsJsonAsync(A + "/orders",
            new CreateOrderRequest(Guid.NewGuid(), new(fixture.CompanyA.InitialUnitId, foreign.Customer.Id,
                foreign.Customer.Addresses[0].Id, "phone", "on_delivery", "cash", [new(own.Product.Id, "exchange", 1, 0, own.Product.Version)])))).StatusCode);
        using var forged = new HttpRequestMessage(HttpMethod.Post, A + "/units")
        {
            Content = JsonContent.Create(new { tenantId = fixture.CompanyB.Id, name = "Unidade sem desvio", address = "Rua revisão, 1" })
        };
        forged.Headers.Add("X-Tenant-Id", fixture.CompanyB.Id.ToString());
        var created = await Created<UnitResponse>(await fixture.OwnerA.SendAsync(forged));
        Assert.Equal(HttpStatusCode.OK, (await fixture.OwnerA.GetAsync(A + $"/units/{created.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.GetAsync(B + $"/units/{created.Id}")).StatusCode);

        await using (var connection = new NpgsqlConnection(fixture.RuntimeConnection))
        {
            await connection.OpenAsync();
            var tables = new List<(string Name, string Key)>();
            await using (var reader = await new NpgsqlCommand("""
                SELECT c.relname, CASE WHEN c.relname='tenants' THEN 'id' ELSE 'tenant_id' END
                FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
                WHERE n.nspname='public' AND c.relkind='r' AND (c.relname='tenants' OR EXISTS (
                    SELECT 1 FROM pg_attribute a WHERE a.attrelid=c.oid AND a.attname='tenant_id' AND NOT a.attisdropped))
                ORDER BY c.relname
                """, connection).ExecuteReaderAsync())
                while (await reader.ReadAsync()) tables.Add((reader.GetString(0), reader.GetString(1)));
            Assert.True(tables.Count >= 21);
            foreach (var (table, _) in tables)
                Assert.Equal(0L, await new NpgsqlCommand($"SELECT count(*) FROM public.\"{table}\"", connection).ExecuteScalarAsync());
            await using var tx = await connection.BeginTransactionAsync();
            await using (var select = new NpgsqlCommand("SELECT set_config('app.tenant_id',@tenant,true),set_config('app.user_id',@user,true)", connection))
            {
                select.Parameters.AddWithValue("tenant", fixture.CompanyA.Id.ToString());
                select.Parameters.AddWithValue("user", fixture.UserA.ToString());
                await select.ExecuteNonQueryAsync();
            }
            foreach (var (table, key) in tables)
            {
                await using var read = new NpgsqlCommand($"SELECT count(*) FROM public.\"{table}\" WHERE {key}=@foreign", connection);
                read.Parameters.AddWithValue("foreign", fixture.CompanyB.Id);
                Assert.Equal(0L, await read.ExecuteScalarAsync());
                await using var mutate = new NpgsqlCommand($"DELETE FROM public.\"{table}\" WHERE {key}=@foreign", connection);
                mutate.Parameters.AddWithValue("foreign", fixture.CompanyB.Id);
                Assert.Equal(0, await mutate.ExecuteNonQueryAsync());
            }
            await tx.RollbackAsync();
        }
        await using var reused = new NpgsqlConnection(fixture.RuntimeConnection);
        await reused.OpenAsync();
        Assert.Equal(0L, await new NpgsqlCommand("SELECT count(*) FROM orders", reused).ExecuteScalarAsync());
    }

    [Fact]
    public async Task A_shared_identity_keeps_roles_separate_and_revoking_one_company_preserves_the_other()
    {
        var shared = await fixture.NewUserAsync();
        using var client = shared.Client;
        var rolesA = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(A + "/roles"))!;
        var rolesB = (await fixture.OwnerB.GetFromJsonAsync<RoleResponse[]>(B + "/roles"))!;
        _ = await Created<MemberResponse>(await fixture.OwnerA.PostAsJsonAsync(A + "/members",
            new AddMemberRequest(shared.Id, rolesA.Single(r => r.Name == "Atendente").Id, false, [fixture.CompanyA.InitialUnitId])));
        var membershipB = await Created<MemberResponse>(await fixture.OwnerB.PostAsJsonAsync(B + "/members",
            new AddMemberRequest(shared.Id, rolesB.Single(r => r.Name == "Administrador").Id, true, [])));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(A + "/products", new CreateProductRequest("DENIED", "Sem permissão", 10m, null, null))).StatusCode);
        _ = await Created<ProductResponse>(await client.PostAsJsonAsync(B + "/products", new CreateProductRequest("ALLOWED", "Permitido na empresa B", 10m, null, null)));
        var me = (await client.GetFromJsonAsync<MeResponse>("/api/v1/me"))!;
        Assert.Equal(2, me.Tenants.Length);
        (await fixture.OwnerB.DeleteAsync(B + $"/members/{membershipB.Id}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(B + "/context")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(A + "/units")).StatusCode);
        Assert.Equal(fixture.CompanyA.Id, Assert.Single((await client.GetFromJsonAsync<MeResponse>("/api/v1/me"))!.Tenants).Id);
    }

    [Fact]
    public async Task Invalid_bearer_header_cannot_bypass_csrf_for_a_cookie_session()
    {
        using var client = await fixture.LoginAsync("owner-a@test.invalid", cookies: true);
        using var request = new HttpRequestMessage(HttpMethod.Post, A + "/units")
        { Content = JsonContent.Create(new CreateUnitRequest("Bloqueada", "Rua revisão")) };
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer invalid-token");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(request)).StatusCode);
    }
}
