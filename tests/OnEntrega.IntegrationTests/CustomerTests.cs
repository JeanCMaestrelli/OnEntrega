using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.IntegrationTests;

public sealed class CustomerTests(AccessFixture fixture) : IClassFixture<AccessFixture>
{
    private string A => $"/api/v1/tenants/{fixture.CompanyA.Id}";
    private string B => $"/api/v1/tenants/{fixture.CompanyB.Id}";
    private static CustomerAddressRequest Address(string label = "Casa", bool primary = true) =>
        new(null, label, new AddressDetails("01001000", "Praça da Sé", "10a", "Sé", "São Paulo", "sp"), primary, "apto 2", "ao lado do mercado");
    private async Task<CustomerResponse> Create(string name, string phone = "(41) 99988-7766", bool allow = false, HttpClient? client = null, string? path = null)
    {
        var response = await (client ?? fixture.OwnerA).PostAsJsonAsync((path ?? A) + "/customers", new CreateCustomerRequest(name, phone, [Address()], allow, " portão azul "));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CustomerResponse>())!;
    }
    private static CustomerAddressRequest[] Addresses(CustomerResponse c) => c.Addresses.Select(a => new CustomerAddressRequest(a.Id, a.Label, a.AddressDetails, a.IsPrimary, a.Complement, a.Reference)).ToArray();
    private static UpdateCustomerRequest Edit(CustomerResponse c, bool? allow = null) => new(c.Name, c.PhoneNumber, Addresses(c), c.IsActive, c.Version, allow, c.Notes);

    [Fact]
    public async Task Customer_and_multiple_addresses_are_normalized_edited_and_preserved_when_removed()
    {
        var response = await fixture.OwnerA.PostAsJsonAsync(A + "/customers", new CreateCustomerRequest(" Maria teste ", "(41) 99988-7766", [Address(), Address("Trabalho", false)], Notes: "portão azul"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var customer = (await response.Content.ReadFromJsonAsync<CustomerResponse>())!;
        Assert.Equal("MARIA TESTE", customer.Name); Assert.Equal("41999887766", customer.PhoneNumber); Assert.Equal("PORTÃO AZUL", customer.Notes);
        Assert.False(customer.AllowPayLater); Assert.Equal(1, customer.CreditPolicyVersion); Assert.Equal(2, customer.Addresses.Length);
        var home = customer.Addresses.Single(a => a.IsPrimary); var work = customer.Addresses.Single(a => !a.IsPrimary);
        Assert.Equal("PRAÇA DA SÉ", home.AddressDetails.Street); Assert.Equal("SP", home.AddressDetails.State); Assert.Equal("APTO 2", home.Complement);
        var request = Edit(customer) with { Name = "Maria editada", Addresses = [new(home.Id, home.Label, home.AddressDetails with { Number = "11b" }, false), Address("Sítio")] };
        var updatedResponse = await fixture.OwnerA.PutAsJsonAsync(A + "/customers/" + customer.Id, request);
        Assert.Equal(HttpStatusCode.OK, updatedResponse.StatusCode);
        var updated = (await updatedResponse.Content.ReadFromJsonAsync<CustomerResponse>())!;
        Assert.Equal(customer.Id, updated.Id); Assert.Equal(customer.Version + 1, updated.Version); Assert.Equal(2, updated.Addresses.Length);
        Assert.Equal("11B", updated.Addresses.Single(a => a.Id == home.Id).AddressDetails.Number); Assert.Equal("SÍTIO", updated.Addresses.Single(a => a.IsPrimary).Label);
        var ctx = new TenantContext(); await using var db = fixture.OpenRuntimeContext(ctx);
        await using var tx = await TenantTransaction.BeginAsync(db, fixture.UserA, default);
        await TenantTransaction.SelectTenantAsync(db, ctx, fixture.CompanyA.Id, fixture.UserA, default);
        Assert.False((await db.CustomerAddresses.SingleAsync(a => a.Id == work.Id)).IsActive);
        Assert.Equal(2, await db.AuditEvents.CountAsync(a => a.EntityId == customer.Id));
    }

    [Fact]
    public async Task Credit_requires_company_wide_permission_and_has_an_independent_version()
    {
        var person = await fixture.NewUserAsync(); using var client = person.Client;
        var roles = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(A + "/roles"))!;
        var linked = (await (await fixture.OwnerA.PostAsJsonAsync(A + "/members", new AddMemberRequest(person.Id, roles.Single(r => r.Name == "Atendente").Id, false, [fixture.CompanyA.InitialUnitId]))).Content.ReadFromJsonAsync<MemberResponse>())!;
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(A + "/customers", new CreateCustomerRequest("Crédito indevido", "41977776666", [Address()], true))).StatusCode);
        Assert.Equal(0, (await fixture.OwnerA.GetFromJsonAsync<CustomerPage>(A + "/customers?phoneNumber=41977776666"))!.Total);
        var customer = await Create("Cliente de crédito", client: client);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(A + "/customers/" + customer.Id, Edit(customer, true) with { Name = "Não gravar" })).StatusCode);
        var grant = await fixture.OwnerA.PutAsJsonAsync(A + "/customers/" + customer.Id, Edit(customer, true));
        var allowed = (await grant.Content.ReadFromJsonAsync<CustomerResponse>())!; grant.EnsureSuccessStatusCode();
        Assert.True(allowed.AllowPayLater); Assert.Equal(2, allowed.CreditPolicyVersion);
        var renamedResponse = await client.PutAsJsonAsync(A + "/customers/" + customer.Id, Edit(allowed) with { Name = "Atendente editou" });
        renamedResponse.EnsureSuccessStatusCode(); var renamed = (await renamedResponse.Content.ReadFromJsonAsync<CustomerResponse>())!;
        Assert.True(renamed.AllowPayLater); Assert.Equal(allowed.CreditPolicyVersion, renamed.CreditPolicyVersion);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(A + "/customers/" + customer.Id, Edit(customer))).StatusCode);
        var revoke = await fixture.OwnerA.PutAsJsonAsync(A + "/customers/" + customer.Id, Edit(renamed, false));
        revoke.EnsureSuccessStatusCode(); Assert.Equal(3, (await revoke.Content.ReadFromJsonAsync<CustomerResponse>())!.CreditPolicyVersion);
        (await fixture.OwnerA.PutAsJsonAsync(A + "/members/" + linked.Id, new UpdateMemberRequest("Administrador local", roles.Single(r => r.Name == "Administrador").Id, false, [fixture.CompanyA.InitialUnitId], linked.Version))).EnsureSuccessStatusCode();
        var current = (await client.GetFromJsonAsync<CustomerResponse>(A + "/customers/" + customer.Id))!;
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(A + "/customers/" + customer.Id, Edit(current, true))).StatusCode);
    }

    [Fact]
    public async Task Customers_and_addresses_are_isolated_by_company_and_addresses_cannot_be_reassigned()
    {
        var own = await Create("Empresa A"); var other = await Create("Empresa B", client: fixture.OwnerB, path: B);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.GetAsync(A + "/customers/" + other.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.PutAsJsonAsync(A + "/customers/" + other.Id, Edit(other))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PutAsJsonAsync(A + "/customers/" + own.Id, Edit(own) with { Addresses = Addresses(other) })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.GetAsync(B + "/customers")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.Platform.GetAsync(A + "/customers")).StatusCode);
        var person = await fixture.NewUserAsync(); using var driver = person.Client;
        var role = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(A + "/roles"))!.Single(r => r.Name == "Entregador");
        (await fixture.OwnerA.PostAsJsonAsync(A + "/members", new AddMemberRequest(person.Id, role.Id, false, [fixture.CompanyA.InitialUnitId]))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await driver.GetAsync(A + "/customers")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await driver.PutAsJsonAsync(A + "/customers/" + own.Id, Edit(own))).StatusCode);
        using var anonymous = fixture.Anonymous(); Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(A + "/customers")).StatusCode);
    }

    [Fact]
    public async Task Shared_phones_are_allowed_and_search_pagination_and_status_filters_run_on_the_server()
    {
        var records = new List<CustomerResponse>();
        for (var i = 0; i < 6; i++) records.Add(await Create($"Paginado {i}", "(41) 3333-2222"));
        var page = (await fixture.OwnerA.GetFromJsonAsync<CustomerPage>(A + "/customers?search=paginado&page=2&pageSize=2"))!;
        Assert.Equal(6, page.Total); Assert.Equal(2, page.Items.Length); Assert.Equal("PAGINADO 2", page.Items[0].Name);
        var duplicate = (await fixture.OwnerA.GetFromJsonAsync<CustomerPage>(A + $"/customers?phoneNumber=(41)%203333-2222&excludeId={records[0].Id}&pageSize=1"))!;
        Assert.Equal(5, duplicate.Total); Assert.Single(duplicate.Items);
        (await fixture.OwnerA.PutAsJsonAsync(A + "/customers/" + records[0].Id, Edit(records[0]) with { IsActive = false })).EnsureSuccessStatusCode();
        Assert.Single((await fixture.OwnerA.GetFromJsonAsync<CustomerPage>(A + "/customers?search=33332222&isActive=false"))!.Items);
        Assert.Equal(5, (await fixture.OwnerA.GetFromJsonAsync<CustomerPage>(A + "/customers?search=(41)%203333-2222&isActive=true"))!.Total);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.GetAsync(A + "/customers?pageSize=101")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.GetAsync(A + "/customers?page=0")).StatusCode);
    }

    [Fact]
    public async Task Invalid_customer_or_nested_addresses_are_rejected_without_creating_partial_records()
    {
        var request = new CreateCustomerRequest("Dados inválidos", "41955552222", [Address()]);
        foreach (var invalid in new[] {
            request with { Name = " " }, request with { PhoneNumber = "123" }, request with { Notes = new string('x', 1001) },
            request with { Addresses = [] }, request with { Addresses = [null!] },
            request with { Addresses = [Address() with { AddressDetails = null }] },
            request with { Addresses = [Address() with { AddressDetails = Address().AddressDetails! with { State = "XX" } }] },
            request with { Addresses = [Address() with { IsPrimary = false }] },
            request with { Addresses = [Address(), Address("Trabalho")] },
            request with { Addresses = [Address() with { Id = Guid.NewGuid() }] },
            request with { Addresses = Enumerable.Range(0, 11).Select(i => Address(i.ToString(), i == 0)).ToArray() },
        }) Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(A + "/customers", invalid)).StatusCode);
        Assert.Equal(0, (await fixture.OwnerA.GetFromJsonAsync<CustomerPage>(A + "/customers?phoneNumber=41955552222"))!.Total);
    }

    [Fact]
    public async Task Cookie_writes_require_csrf_and_database_rls_and_composite_keys_protect_customer_data()
    {
        using var cookie = await fixture.LoginAsync("owner-a@test.invalid", cookies: true);
        var request = new CreateCustomerRequest("Protegido", "41955553333", [Address()]);
        Assert.Equal(HttpStatusCode.BadRequest, (await cookie.PostAsJsonAsync(A + "/customers", request)).StatusCode);
        var csrf = (await cookie.GetFromJsonAsync<AccessFixture.Csrf>("/api/v1/auth/csrf"))!; cookie.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf.Token);
        Assert.Equal(HttpStatusCode.Created, (await cookie.PostAsJsonAsync(A + "/customers", request)).StatusCode);
        var foreign = await Create("SQL estrangeiro", client: fixture.OwnerB, path: B);
        await using var connection = new NpgsqlConnection(fixture.RuntimeConnection); await connection.OpenAsync();
        Assert.Equal(0L, await new NpgsqlCommand("SELECT count(*) FROM customers", connection).ExecuteScalarAsync());
        Assert.Equal(0L, await new NpgsqlCommand("SELECT count(*) FROM customer_addresses", connection).ExecuteScalarAsync());
        await using var tx = await connection.BeginTransactionAsync();
        var context = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenant, true)", connection); context.Parameters.AddWithValue("tenant", fixture.CompanyA.Id.ToString()); await context.ExecuteNonQueryAsync();
        var insert = new NpgsqlCommand("INSERT INTO customer_addresses (id,tenant_id,customer_id,label,postal_code,street,number,neighborhood,city,state,is_primary,is_active) VALUES (@id,@tenant,@customer,'Tentativa','01001000','Rua','1','Centro','Cidade','SP',true,true)", connection);
        insert.Parameters.AddWithValue("id", Guid.NewGuid()); insert.Parameters.AddWithValue("tenant", fixture.CompanyA.Id); insert.Parameters.AddWithValue("customer", foreign.Id);
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, (await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync())).SqlState);
        await tx.RollbackAsync();
    }
}
