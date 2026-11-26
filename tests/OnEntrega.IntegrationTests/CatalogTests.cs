using System.Net;
using System.Net.Http.Json;
using Npgsql;
using OnEntrega.Contracts.V1;

namespace OnEntrega.IntegrationTests;

public sealed class CatalogTests(AccessFixture fixture) : IClassFixture<AccessFixture>
{
    private string A => $"/api/v1/tenants/{fixture.CompanyA.Id}/products";
    private string B => $"/api/v1/tenants/{fixture.CompanyB.Id}/products";
    private async Task<ProductResponse> Product(string code, HttpClient? client = null, string? path = null)
    {
        var response = await (client ?? fixture.OwnerA).PostAsJsonAsync(path ?? A, new CreateProductRequest(code, " Produto " + code + " ", 125.50m, 300.99m, 180m));
        response.EnsureSuccessStatusCode(); return (await response.Content.ReadFromJsonAsync<ProductResponse>())!;
    }
    private static UpdateProductRequest Edit(ProductResponse p) => new(p.Code, p.Name, p.ExchangePrice, p.FullContainerPrice, p.EmptyContainerPrice, p.IsActive, p.Version);

    [Fact]
    public async Task One_product_has_independent_prices_for_three_modes_and_edits_preserve_its_identity()
    {
        var product = await Product("agua20");
        Assert.Equal("AGUA20", product.Code); Assert.Equal("PRODUTO AGUA20", product.Name);
        Assert.Equal(125.50m, product.ExchangePrice); Assert.Equal(300.99m, product.FullContainerPrice); Assert.Equal(180m, product.EmptyContainerPrice);
        var request = Edit(product) with { Name = "Água 20 L", ExchangePrice = 10.25m, EmptyContainerPrice = null };
        var response = await fixture.OwnerA.PutAsJsonAsync(A + "/" + product.Id, request); response.EnsureSuccessStatusCode();
        var updated = (await response.Content.ReadFromJsonAsync<ProductResponse>())!;
        Assert.Equal(product.Id, updated.Id); Assert.Equal("ÁGUA 20 L", updated.Name); Assert.Equal(10.25m, updated.ExchangePrice);
        Assert.Null(updated.EmptyContainerPrice); Assert.Equal(300.99m, updated.FullContainerPrice); Assert.Equal(product.Version + 1, updated.Version);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PutAsJsonAsync(A + "/" + product.Id, request)).StatusCode);
        Assert.Equal(updated, await fixture.OwnerA.GetFromJsonAsync<ProductResponse>(A + "/" + product.Id));
        Assert.Single((await fixture.OwnerA.GetFromJsonAsync<ProductPage>(A + "?search=AGUA20"))!.Items);
    }

    [Fact]
    public async Task Each_mode_rejects_invalid_prices_and_active_products_require_at_least_one_mode()
    {
        var request = new CreateProductRequest("VALID", "Validação", null, null, null);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(A, request)).StatusCode);
        foreach (var price in new[] { 0m, -1m, 0.001m, 10.555m, 10000000000m })
        foreach (var invalid in new[] { request with { ExchangePrice = price }, request with { FullContainerPrice = price }, request with { EmptyContainerPrice = price } })
            Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(A, invalid)).StatusCode);
        foreach (var invalid in new[] { request with { Code = "INVÁLIDO", ExchangePrice = 1m }, request with { Name = " ", ExchangePrice = 1m } })
            Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(A, invalid)).StatusCode);
        var draft = await fixture.OwnerA.PostAsJsonAsync(A, request with { IsActive = false }); draft.EnsureSuccessStatusCode();
        var product = (await draft.Content.ReadFromJsonAsync<ProductResponse>())!;
        Assert.False(product.IsActive); Assert.Null(product.ExchangePrice);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PutAsJsonAsync(A + "/" + product.Id, Edit(product) with { IsActive = true })).StatusCode);
        var activate = await fixture.OwnerA.PutAsJsonAsync(A + "/" + product.Id, Edit(product) with { IsActive = true, EmptyContainerPrice = 0.01m }); activate.EnsureSuccessStatusCode();
        var saved = (await activate.Content.ReadFromJsonAsync<ProductResponse>())!;
        Assert.True(saved.IsActive); Assert.Equal(0.01m, saved.EmptyContainerPrice); Assert.Null(saved.ExchangePrice); Assert.Null(saved.FullContainerPrice);
    }

    [Fact]
    public async Task Codes_remain_unique_including_inactive_products_and_can_repeat_in_other_companies()
    {
        var product = await Product("unico");
        (await fixture.OwnerA.PutAsJsonAsync(A + "/" + product.Id, Edit(product) with { IsActive = false })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(A, new CreateProductRequest("unico", "Duplicado", 10m, null, null))).StatusCode);
        Assert.NotEqual(product.Id, (await Product("unico", fixture.OwnerB, B)).Id);
        var second = await Product("segundo");
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PutAsJsonAsync(A + "/" + second.Id, Edit(second) with { Code = "unico" })).StatusCode);
    }

    [Fact]
    public async Task Readers_are_company_scoped_and_only_company_wide_admins_manage_modes_and_prices()
    {
        var product = await Product("permissao"); var person = await fixture.NewUserAsync(); using var client = person.Client;
        var root = $"/api/v1/tenants/{fixture.CompanyA.Id}";
        var roles = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(root + "/roles"))!;
        var link = await fixture.OwnerA.PostAsJsonAsync(root + "/members", new AddMemberRequest(person.Id, roles.Single(r => r.Name == "Atendente").Id, false, [fixture.CompanyA.InitialUnitId]));
        var linked = (await link.Content.ReadFromJsonAsync<MemberResponse>())!;
        Assert.Equal(product.Id, (await client.GetFromJsonAsync<ProductResponse>(A + "/" + product.Id))!.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(A + "/" + product.Id, Edit(product))).StatusCode);
        (await fixture.OwnerA.PutAsJsonAsync(root + "/members/" + linked.Id, new UpdateMemberRequest("Admin local", roles.Single(r => r.Name == "Administrador").Id, false, [fixture.CompanyA.InitialUnitId], linked.Version))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(A, new CreateProductRequest("NEGADO", "Negado", 10m, null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.GetAsync(B + "/" + product.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.Platform.GetAsync(A)).StatusCode);
        using var anonymous = fixture.Anonymous(); Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(A)).StatusCode);
        Assert.DoesNotContain((await fixture.OwnerB.GetFromJsonAsync<ProductPage>(B))!.Items, p => p.Id == product.Id);
    }

    [Fact]
    public async Task Search_status_and_pagination_are_applied_on_the_server()
    {
        var products = new List<ProductResponse>(); for (var i = 0; i < 6; i++) products.Add(await Product($"PAG-{i}"));
        var result = (await fixture.OwnerA.GetFromJsonAsync<ProductPage>(A + "?search=pag-&page=2&pageSize=2"))!;
        Assert.Equal(6, result.Total); Assert.Equal(2, result.Items.Length); Assert.Equal("PAG-2", result.Items[0].Code);
        (await fixture.OwnerA.PutAsJsonAsync(A + "/" + products[0].Id, Edit(products[0]) with { IsActive = false })).EnsureSuccessStatusCode();
        Assert.Single((await fixture.OwnerA.GetFromJsonAsync<ProductPage>(A + "?search=pag-&isActive=false"))!.Items);
        Assert.Equal(5, (await fixture.OwnerA.GetFromJsonAsync<ProductPage>(A + "?search=pag-&isActive=true"))!.Total);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.GetAsync(A + "?pageSize=101")).StatusCode);
    }

    [Fact]
    public async Task Cookie_writes_require_csrf_and_database_checks_and_rls_protect_unified_products()
    {
        using var cookie = await fixture.LoginAsync("owner-a@test.invalid", cookies: true);
        var request = new CreateProductRequest("COOKIE", "Produto seguro", 25.10m, null, null);
        Assert.Equal(HttpStatusCode.BadRequest, (await cookie.PostAsJsonAsync(A, request)).StatusCode);
        var csrf = (await cookie.GetFromJsonAsync<AccessFixture.Csrf>("/api/v1/auth/csrf"))!; cookie.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf.Token);
        Assert.Equal(HttpStatusCode.Created, (await cookie.PostAsJsonAsync(A, request)).StatusCode);
        await using var connection = new NpgsqlConnection(fixture.RuntimeConnection); await connection.OpenAsync();
        Assert.Equal(0L, await new NpgsqlCommand("SELECT count(*) FROM catalog_products", connection).ExecuteScalarAsync());
        Assert.Equal(0L, await new NpgsqlCommand("SELECT count(*) FROM legacy_stock_items", connection).ExecuteScalarAsync());
        foreach (var scenario in new[] { (Tenant: fixture.CompanyA.Id, Price: 0m, Active: true, Error: PostgresErrorCodes.CheckViolation), (Tenant: fixture.CompanyB.Id, Price: 1m, Active: true, Error: PostgresErrorCodes.InsufficientPrivilege) })
        {
            await using var tx = await connection.BeginTransactionAsync();
            var context = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenant, true)", connection); context.Parameters.AddWithValue("tenant", fixture.CompanyA.Id.ToString()); await context.ExecuteNonQueryAsync();
            var insert = new NpgsqlCommand("INSERT INTO catalog_products (id,tenant_id,code,name,exchange_price,is_active,version) VALUES (@id,@tenant,'SQL-INVALID','Tentativa',@price,@active,1)", connection);
            insert.Parameters.AddWithValue("id", Guid.NewGuid()); insert.Parameters.AddWithValue("tenant", scenario.Tenant); insert.Parameters.AddWithValue("price", scenario.Price); insert.Parameters.AddWithValue("active", scenario.Active);
            Assert.Equal(scenario.Error, (await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync())).SqlState); await tx.RollbackAsync();
        }
    }
}
