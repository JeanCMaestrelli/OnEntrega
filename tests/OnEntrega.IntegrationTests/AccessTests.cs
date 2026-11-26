using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Domain.Access;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.IntegrationTests;

public sealed class AccessTests(AccessFixture fixture) : IClassFixture<AccessFixture>
{
    private string A => $"/api/v1/tenants/{fixture.CompanyA.Id}";
    private string B => $"/api/v1/tenants/{fixture.CompanyB.Id}";

    [Fact]
    public async Task Platform_user_directory_lists_active_company_links_and_combines_filters()
    {
        var user = await fixture.NewUserAsync();
        using var client = user.Client;
        var me = (await client.GetFromJsonAsync<MeResponse>("/api/v1/me"))!;
        var rolesA = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(A + "/roles"))!;
        var rolesB = (await fixture.OwnerB.GetFromJsonAsync<RoleResponse[]>(B + "/roles"))!;
        var memberA = await fixture.OwnerA.PostAsJsonAsync(A + "/members", new AddMemberRequest(user.Id, rolesA[0].Id, true, []));
        var createdA = (await memberA.Content.ReadFromJsonAsync<MemberResponse>())!;
        (await fixture.OwnerB.PostAsJsonAsync(B + "/members", new AddMemberRequest(user.Id, rolesB[0].Id, true, []))).EnsureSuccessStatusCode();
        var email = Guid.NewGuid().ToString("N") + "@unassigned.invalid";
        var orphan = await fixture.Platform.PostAsJsonAsync("/api/v1/platform/users", new CreateCompanyUserRequest("Pessoa sem vínculo", "41988880000", "Test-Only-Strong-Password-2026!"));
        var orphanId = (await orphan.Content.ReadFromJsonAsync<UserResponse>())!.Id;
        var path = "/api/v1/platform/users";
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.OwnerA.GetAsync(path)).StatusCode);
        var users = (await fixture.Platform.GetFromJsonAsync<PlatformUserResponse[]>(path))!;
        var linked = users.Single(u => u.Id == user.Id);
        Assert.Equal(2, linked.Companies.Length);
        Assert.Contains(linked.Companies, c => c.Id == fixture.CompanyA.Id && c.Name == fixture.CompanyA.Name);
        Assert.Contains(linked.Companies, c => c.Id == fixture.CompanyB.Id);
        var filtered = (await fixture.Platform.GetFromJsonAsync<PlatformUserResponse[]>($"{path}?tenantId={fixture.CompanyA.Id}&search={me.Name!.ToUpperInvariant()}"))!;
        Assert.Equal(user.Id, Assert.Single(filtered).Id);
        Assert.Equal(2, filtered[0].Companies.Length);
        Assert.Empty((await fixture.Platform.GetFromJsonAsync<PlatformUserResponse[]>($"{path}?tenantId={Guid.NewGuid()}"))!);
        var unassigned = (await fixture.Platform.GetFromJsonAsync<PlatformUserResponse[]>($"{path}?unassigned=true"))!;
        Assert.Contains(unassigned, u => u.Id == orphanId && u.Companies.Length == 0);
        Assert.DoesNotContain(unassigned, u => u.Id == user.Id);
        (await fixture.OwnerA.DeleteAsync(A + $"/members/{createdA.Id}")).EnsureSuccessStatusCode();
        var afterRevocation = (await fixture.Platform.GetFromJsonAsync<PlatformUserResponse[]>($"{path}?search={me.PhoneNumber}"))!;
        Assert.Equal(fixture.CompanyB.Id, Assert.Single(Assert.Single(afterRevocation).Companies).Id);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.Platform.GetAsync(A + "/units")).StatusCode);
    }

    [Fact]
    public async Task Inactive_cookie_session_is_cleared_and_can_sign_in_as_an_active_account()
    {
        var email = Guid.NewGuid().ToString("N") + "@test.invalid";
        var created = await fixture.Platform.PostAsJsonAsync("/api/v1/platform/team",
            new CreateUserRequest(email, "Test-Only-Strong-Password-2026!"));
        var member = (await created.Content.ReadFromJsonAsync<PlatformMemberResponse>())!;
        using var client = await fixture.LoginAsync(email, cookies: true);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await fixture.Platform.PutAsJsonAsync($"/api/v1/platform/team/{member.Id}",
            new UpdatePlatformMemberRequest(email, false))).StatusCode);
        // The first request after deactivation must still allow the public login page.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/adm")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/platform/team")).StatusCode);
        var csrf = (await client.GetFromJsonAsync<AccessFixture.Csrf>("/api/v1/auth/csrf"))!;
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf.Token);
        var login = await client.PostAsJsonAsync("/api/v1/auth/login?useCookies=true",
            new { email = "platform@test.invalid", password = "Test-Only-Strong-Password-2026!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var me = (await client.GetFromJsonAsync<MeResponse>("/api/v1/me"))!;
        Assert.True(me.IsPlatformAdmin);
        Assert.Equal("platform@test.invalid", me.Email);
    }

    [Fact]
    public async Task Platform_member_edit_updates_login_and_status_without_editing_distributor_accounts()
    {
        var email = Guid.NewGuid().ToString("N") + "@test.invalid";
        var created = await fixture.Platform.PostAsJsonAsync("/api/v1/platform/team",
            new CreateUserRequest(email, "Test-Only-Strong-Password-2026!"));
        var member = (await created.Content.ReadFromJsonAsync<PlatformMemberResponse>())!;
        var path = $"/api/v1/platform/team/{member.Id}";
        var changedEmail = "edited-" + email;
        var update = new UpdatePlatformMemberRequest(changedEmail, true);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.OwnerA.PutAsJsonAsync(path, update)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.Platform.PutAsJsonAsync($"/api/v1/platform/team/{fixture.UserA}", update)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await fixture.Platform.PutAsJsonAsync(path, update)).StatusCode);
        using var edited = await fixture.LoginAsync(changedEmail);
        Assert.Equal(changedEmail, (await edited.GetFromJsonAsync<MeResponse>("/api/v1/me"))!.Email);
        Assert.Equal(HttpStatusCode.BadRequest, (await edited.PutAsJsonAsync(path, update with { IsActive = false })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.Platform.PutAsJsonAsync(path, update with { Email = "platform@test.invalid" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await fixture.Platform.PutAsJsonAsync(path, update with { IsActive = false })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await edited.GetAsync("/api/v1/platform/team")).StatusCode);
        var team = (await fixture.Platform.GetFromJsonAsync<PlatformMemberResponse[]>("/api/v1/platform/team"))!;
        Assert.False(team.Single(m => m.Id == member.Id).IsActive);
        Assert.Equal(HttpStatusCode.OK, (await fixture.Platform.PutAsJsonAsync(path, update)).StatusCode);
    }

    [Fact]
    public async Task Platform_team_is_separate_from_distributor_identities_and_requires_platform_permission()
    {
        var email = Guid.NewGuid().ToString("N") + "@test.invalid";
        var request = new CreateUserRequest(email, "Test-Only-Strong-Password-2026!");
        using var anonymous = fixture.Anonymous();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/platform/team")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.OwnerA.GetAsync("/api/v1/platform/team")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.OwnerA.PostAsJsonAsync("/api/v1/platform/team", request)).StatusCode);
        var created = await fixture.Platform.PostAsJsonAsync("/api/v1/platform/team", request);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var member = (await created.Content.ReadFromJsonAsync<PlatformMemberResponse>())!;
        Assert.True(member.IsActive);
        using var admin = await fixture.LoginAsync(email);
        var me = (await admin.GetFromJsonAsync<MeResponse>("/api/v1/me"))!;
        Assert.True(me.IsPlatformAdmin);
        Assert.Empty(me.Tenants);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/v1/platform/team")).StatusCode);
        var team = (await admin.GetFromJsonAsync<PlatformMemberResponse[]>("/api/v1/platform/team"))!;
        Assert.Contains(team, u => u.Id == member.Id);
        var companyUsers = (await admin.GetFromJsonAsync<UserResponse[]>("/api/v1/platform/users"))!;
        Assert.DoesNotContain(companyUsers, u => u.Id == member.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(A + "/units")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/v1/platform/tenants",
            new CreateTenantRequest("Empresa inválida", member.Id, "Base", "Rua, 1", LegalName: "Empresa Inválida Ltda."))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.Platform.PostAsJsonAsync("/api/v1/platform/team", request)).StatusCode);
    }

    [Fact]
    public async Task Company_keeps_legal_name_separate_from_the_display_name()
    {
        var owner = await fixture.NewUserAsync();
        using var client = owner.Client;
        var request = new CreateTenantRequest("Água Boa", owner.Id, "Base Centro", "Rua Central, 10",
            LegalName: "  Água Boa Comércio e Distribuição Ltda.  ");
        var response = await fixture.Platform.PostAsJsonAsync("/api/v1/platform/tenants", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<TenantResponse>())!;
        Assert.Equal("ÁGUA BOA", created.Name);
        Assert.Equal("ÁGUA BOA COMÉRCIO E DISTRIBUIÇÃO LTDA.", created.LegalName);
        var directory = (await fixture.Platform.GetFromJsonAsync<TenantSummary[]>("/api/v1/platform/tenants"))!;
        Assert.Equal(created.LegalName, directory.Single(t => t.Id == created.Id).LegalName);
        var me = (await client.GetFromJsonAsync<MeResponse>("/api/v1/me"))!;
        var own = Assert.Single(me.Tenants);
        Assert.Equal(created.Name, own.Name);
        Assert.Equal(created.LegalName, own.LegalName);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.GetAsync($"/api/v1/tenants/{created.Id}/context")).StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData(" A ")]
    public async Task Company_requires_a_valid_legal_name(string? legalName)
    {
        var response = await fixture.Platform.PostAsJsonAsync("/api/v1/platform/tenants",
            new CreateTenantRequest("Nome fantasia", fixture.UserA, "Base", "Rua Central, 10", LegalName: legalName));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("LegalName", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Company_rejects_a_legal_name_longer_than_its_storage_limit()
    {
        var response = await fixture.Platform.PostAsJsonAsync("/api/v1/platform/tenants",
            new CreateTenantRequest("Nome fantasia", fixture.UserA, "Base", "Rua Central, 10", LegalName: new string('A', 201)));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Initial_unit_persists_address_fields_and_legacy_edits_do_not_leave_stale_details()
    {
        var owner = await fixture.NewUserAsync();
        using var client = owner.Client;
        var details = new AddressDetails("01001000", " Praça da Sé ", "120", "Sé", "São Paulo", "SP");
        var created = await fixture.Platform.PostAsJsonAsync("/api/v1/platform/tenants",
            new CreateTenantRequest("Empresa com endereço", owner.Id, "Base Centro", "Endereço inicial", details, "Empresa com Endereço Ltda."));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var company = (await created.Content.ReadFromJsonAsync<TenantResponse>())!;
        var path = $"/api/v1/tenants/{company.Id}/units/{company.InitialUnitId}";
        var unit = (await client.GetFromJsonAsync<UnitResponse>(path))!;
        Assert.Equal(details with { Street = "PRAÇA DA SÉ", Neighborhood = "SÉ", City = "SÃO PAULO" }, unit.AddressDetails);
        Assert.Contains("PRAÇA DA SÉ, 120", unit.Address);
        Assert.Contains("01001-000", unit.Address);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.GetAsync(path)).StatusCode);
        var rename = await client.PutAsJsonAsync(path, new UpdateUnitRequest("Outro nome", unit.Address, unit.Version));
        var renamed = (await rename.Content.ReadFromJsonAsync<UnitResponse>())!;
        Assert.Equal(unit.AddressDetails, renamed.AddressDetails);
        var changedDetails = details with { Number = "250", Street = "Praça da Sé" };
        var edit = await client.PutAsJsonAsync(path, new UpdateUnitRequest("Outro nome", unit.Address, renamed.Version, changedDetails));
        var edited = (await edit.Content.ReadFromJsonAsync<UnitResponse>())!;
        Assert.Equal(changedDetails with { Street = "PRAÇA DA SÉ", Neighborhood = "SÉ", City = "SÃO PAULO" }, edited.AddressDetails);
        var legacyEdit = await client.PutAsJsonAsync(path, new UpdateUnitRequest("Outro nome", "Rua alterada, 10", edited.Version));
        var legacy = (await legacyEdit.Content.ReadFromJsonAsync<UnitResponse>())!;
        Assert.Equal("RUA ALTERADA, 10", legacy.Address);
        Assert.Null(legacy.AddressDetails);
    }

    [Theory]
    [InlineData("123", "Rua válida", "SP", "PostalCode")]
    [InlineData("01001000", " ", "SP", "Street")]
    [InlineData("01001000", "Rua válida", "ZZ", "State")]
    public async Task Structured_address_is_validated_by_the_server(string postalCode, string street, string state, string field)
    {
        var response = await fixture.OwnerA.PostAsJsonAsync(A + "/units", new CreateUnitRequest("Base inválida", "Endereço",
            new AddressDetails(postalCode, street, "10", "Centro", "São Paulo", state)));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(field, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Session_lists_only_own_companies_and_platform_directory_never_grants_operations_access()
    {
        var me = (await fixture.OwnerA.GetFromJsonAsync<MeResponse>("/api/v1/me"))!;
        Assert.Equal(fixture.UserA, me.Id);
        Assert.False(me.IsPlatformAdmin);
        Assert.Single(me.Tenants);
        Assert.Equal(fixture.CompanyA.Id, me.Tenants[0].Id);
        Assert.Equal("DISTRIBUIDORA A", me.Tenants[0].Name);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.OwnerA.GetAsync("/api/v1/platform/tenants")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.OwnerA.GetAsync("/api/v1/platform/users")).StatusCode);
        var directory = (await fixture.Platform.GetFromJsonAsync<TenantSummary[]>("/api/v1/platform/tenants"))!;
        Assert.Contains(directory, c => c.Id == fixture.CompanyA.Id);
        Assert.Contains(directory, c => c.Id == fixture.CompanyB.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.Platform.GetAsync(A + "/units")).StatusCode);
    }

    [Fact]
    public async Task Membership_by_email_is_scoped_and_revocation_removes_company_from_session()
    {
        var user = await fixture.NewUserAsync();
        using var client = user.Client;
        var me = (await client.GetFromJsonAsync<MeResponse>("/api/v1/me"))!;
        var role = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(A + "/roles"))!.Single(r => r.Name == "Atendente");
        var response = await fixture.OwnerA.PostAsJsonAsync(A + "/members/by-email",
            new AddMemberByEmailRequest(me.Email!, role.Id, false, [fixture.CompanyA.InitialUnitId]));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var added = (await response.Content.ReadFromJsonAsync<MemberResponse>())!;
        var listed = (await fixture.OwnerA.GetFromJsonAsync<MemberResponse[]>(A + "/members"))!.Single(m => m.Id == added.Id);
        Assert.Equal(me.Email, listed.Email);
        Assert.Contains("Atendente", listed.RoleNames!);
        Assert.Contains(fixture.CompanyA.InitialUnitId, listed.UnitIds!);
        Assert.Single((await client.GetFromJsonAsync<MeResponse>("/api/v1/me"))!.Tenants);
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.OwnerA.DeleteAsync(A + "/members/" + added.Id)).StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<MeResponse>("/api/v1/me"))!.Tenants);
    }

    [Fact]
    public async Task Anonymous_cannot_read_operations_or_register_an_identity()
    {
        using var client = fixture.Anonymous();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(A + "/units")).StatusCode);
        var csrf = (await client.GetFromJsonAsync<AccessFixture.Csrf>("/api/v1/auth/csrf"))!;
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/v1/auth/register",
            new { email = "anonymous@test.invalid", password = "Strong-Test-Password-123!" })).StatusCode);
    }

    [Fact]
    public async Task Owner_reads_only_their_company_and_cannot_guess_a_foreign_unit()
    {
        var units = await fixture.OwnerA.GetFromJsonAsync<UnitResponse[]>(A + "/units");
        Assert.Contains(units!, u => u.Id == fixture.CompanyA.InitialUnitId);
        Assert.DoesNotContain(units!, u => u.Id == fixture.CompanyB.InitialUnitId);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.GetAsync(B + "/units")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.GetAsync(A + "/units/" + fixture.CompanyB.InitialUnitId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.PutAsJsonAsync(A + "/units/" + fixture.CompanyB.InitialUnitId,
            new UpdateUnitRequest("Invadida", "Outro endereço", 1))).StatusCode);
    }

    [Fact]
    public async Task Tenant_owner_is_not_a_platform_administrator()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.OwnerA.PostAsJsonAsync("/api/v1/platform/tenants",
            new CreateTenantRequest("Outra empresa", fixture.UserA, "Base", "Rua 123", LegalName: "Outra Empresa Ltda."))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.OwnerA.PostAsJsonAsync("/api/v1/auth/register",
            new { email = "not-allowed@test.invalid", password = "Strong-Test-Password-123!" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.Platform.GetAsync(A + "/units")).StatusCode);
    }

    [Fact]
    public async Task Unit_edits_detect_stale_versions()
    {
        var created = await fixture.OwnerA.PostAsJsonAsync(A + "/units", new CreateUnitRequest("Base extra", "Rua 200"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var unit = (await created.Content.ReadFromJsonAsync<UnitResponse>())!;
        Assert.Equal(HttpStatusCode.OK, (await fixture.OwnerA.PutAsJsonAsync(A + "/units/" + unit.Id,
            new UpdateUnitRequest("Novo nome", "Rua 300", unit.Version))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PutAsJsonAsync(A + "/units/" + unit.Id,
            new UpdateUnitRequest("Edição antiga", "Rua 400", unit.Version))).StatusCode);
    }

    [Fact]
    public async Task Attendant_has_only_assigned_units_and_revocation_takes_effect_with_same_token()
    {
        var user = await fixture.NewUserAsync();
        using var client = user.Client;
        var role = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(A + "/roles"))!.Single(r => r.Name == "Atendente");
        var added = await fixture.OwnerA.PostAsJsonAsync(A + "/members",
            new AddMemberRequest(user.Id, role.Id, false, [fixture.CompanyA.InitialUnitId]));
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        var member = (await added.Content.ReadFromJsonAsync<MemberResponse>())!;
        var units = (await client.GetFromJsonAsync<UnitResponse[]>(A + "/units"))!;
        Assert.Single(units);
        Assert.Equal(fixture.CompanyA.InitialUnitId, units[0].Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(A + "/units", new CreateUnitRequest("Não", "Rua 123"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(A + "/members")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.OwnerA.DeleteAsync(A + "/members/" + member.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(A + "/units")).StatusCode);
    }

    [Fact]
    public async Task Membership_cannot_reference_a_role_or_unit_from_another_company()
    {
        var user = await fixture.NewUserAsync();
        using var client = user.Client;
        var roleA = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(A + "/roles"))![0].Id;
        var roleB = (await fixture.OwnerB.GetFromJsonAsync<RoleResponse[]>(B + "/roles"))![0].Id;
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(A + "/members",
            new AddMemberRequest(user.Id, roleB, false, [fixture.CompanyA.InitialUnitId]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(A + "/members",
            new AddMemberRequest(user.Id, roleA, false, [fixture.CompanyB.InitialUnitId]))).StatusCode);
    }

    [Fact]
    public async Task Cookie_mutation_requires_csrf_but_valid_token_allows_it()
    {
        using var client = await fixture.LoginAsync("owner-a@test.invalid", cookies: true);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(A + "/units", new CreateUnitRequest("Sem token", "Rua 100"))).StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Bearer", "invalid");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(A + "/units", new CreateUnitRequest("Cabeçalho inválido", "Rua 100"))).StatusCode);
        client.DefaultRequestHeaders.Authorization = null;
        var csrf = (await client.GetFromJsonAsync<AccessFixture.Csrf>("/api/v1/auth/csrf"))!;
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf.Token);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(A + "/units", new CreateUnitRequest("Com token", "Rua 100"))).StatusCode);
    }

    [Fact]
    public async Task Platform_creates_identity_without_granting_automatic_company_access()
    {
        var email = Guid.NewGuid().ToString("N") + "@test.invalid";
        var response = await fixture.Platform.PostAsJsonAsync("/api/v1/platform/users",
            new CreateCompanyUserRequest("Pessoa criada", "41988880001", "Test-Only-Strong-Password-2026!"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var user = (await response.Content.ReadFromJsonAsync<UserResponse>())!;
        Assert.NotEqual(Guid.Empty, user.Id);
        using var client = fixture.Anonymous();
        var csrf = (await client.GetFromJsonAsync<AccessFixture.Csrf>("/api/v1/auth/csrf"))!;
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf.Token);
        (await client.PostAsJsonAsync("/api/v1/auth/company-login?useCookies=true", new { phoneNumber = "41988880001", password = "Test-Only-Strong-Password-2026!" })).EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        var authenticatedCsrf = (await client.GetFromJsonAsync<AccessFixture.Csrf>("/api/v1/auth/csrf"))!;
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", authenticatedCsrf.Token);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(A + "/units")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/v1/platform/users",
            new CreateUserRequest("blocked@test.invalid", "Test-Only-Strong-Password-2026!"))).StatusCode);
    }

    [Fact]
    public async Task Rls_denies_reads_without_context_even_if_ef_filters_are_bypassed()
    {
        await using var db = fixture.OpenRuntimeContext(new TenantContext());
        Assert.Empty(await db.Units.IgnoreQueryFilters().ToArrayAsync());
        await using var connection = new NpgsqlConnection(fixture.RuntimeConnection);
        await connection.OpenAsync();
        Assert.Equal(0L, await new NpgsqlCommand("SELECT count(*) FROM units", connection).ExecuteScalarAsync());
        Assert.Equal(0L, await new NpgsqlCommand("SELECT count(*) FROM tenants", connection).ExecuteScalarAsync());
    }

    [Fact]
    public async Task Rls_protects_raw_sql_and_transaction_context_does_not_leak_through_pool()
    {
        await using (var connection = new NpgsqlConnection(fixture.RuntimeConnection))
        {
            await connection.OpenAsync();
            await using var tx = await connection.BeginTransactionAsync();
            await SetTenant(connection, fixture.CompanyA.Id);
            await using var command = new NpgsqlCommand("SELECT count(*) FROM units WHERE tenant_id = @tenant", connection);
            command.Parameters.AddWithValue("tenant", fixture.CompanyB.Id);
            Assert.Equal(0L, await command.ExecuteScalarAsync());
            await new NpgsqlCommand("UPDATE units SET name = 'Tentativa'", connection).ExecuteNonQueryAsync();
            await tx.RollbackAsync();
        }
        await using (var reused = new NpgsqlConnection(fixture.RuntimeConnection))
        {
            await reused.OpenAsync();
            Assert.Equal(0L, await new NpgsqlCommand("SELECT count(*) FROM units", reused).ExecuteScalarAsync());
        }
        var companyB = (await fixture.OwnerB.GetFromJsonAsync<UnitResponse[]>(B + "/units"))!;
        Assert.Equal("BASE PRINCIPAL", companyB.Single(u => u.Id == fixture.CompanyB.InitialUnitId).Name);
    }

    [Fact]
    public async Task Composite_foreign_key_rejects_cross_tenant_unit_even_when_tenant_column_is_valid()
    {
        await using var connection = new NpgsqlConnection(fixture.RuntimeConnection);
        await connection.OpenAsync();
        await using var tx = await connection.BeginTransactionAsync();
        await SetTenant(connection, fixture.CompanyA.Id);
        var query = new NpgsqlCommand("SELECT id FROM tenant_memberships WHERE user_id = @user", connection);
        query.Parameters.AddWithValue("user", fixture.UserA);
        var memberId = (Guid)(await query.ExecuteScalarAsync())!;
        var insert = new NpgsqlCommand("INSERT INTO membership_units (tenant_id, membership_id, unit_id) VALUES (@tenant, @member, @unit)", connection);
        insert.Parameters.AddWithValue("tenant", fixture.CompanyA.Id);
        insert.Parameters.AddWithValue("member", memberId);
        insert.Parameters.AddWithValue("unit", fixture.CompanyB.InitialUnitId);
        var exception = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, exception.SqlState);
    }

    [Fact]
    public async Task Cross_tenant_insert_is_rejected_by_database_and_by_write_guard()
    {
        await using (var connection = new NpgsqlConnection(fixture.RuntimeConnection))
        {
            await connection.OpenAsync();
            await using var tx = await connection.BeginTransactionAsync();
            await SetTenant(connection, fixture.CompanyA.Id);
            var insert = new NpgsqlCommand("INSERT INTO units (id, tenant_id, name, address, is_active, version) VALUES (@id, @tenant, 'Inválida', 'Rua 1', true, 1)", connection);
            insert.Parameters.AddWithValue("id", Guid.NewGuid());
            insert.Parameters.AddWithValue("tenant", fixture.CompanyB.Id);
            var exception = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, exception.SqlState);
        }
        var context = new TenantContext();
        context.SetTenant(fixture.CompanyA.Id, fixture.UserA);
        await using var db = fixture.OpenRuntimeContext(context);
        db.Units.Add(new Unit { TenantId = fixture.CompanyB.Id, Name = "Inválida", Address = "Rua 1" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Own_membership_discovery_does_not_reveal_other_users_memberships()
    {
        await using var db = fixture.OpenRuntimeContext(new TenantContext());
        await using var tx = await TenantTransaction.BeginAsync(db, fixture.UserA, default);
        var memberships = await db.Memberships.IgnoreQueryFilters().ToArrayAsync();
        Assert.NotEmpty(memberships);
        Assert.All(memberships, m => Assert.Equal(fixture.UserA, m.UserId));
        Assert.DoesNotContain(memberships, m => m.TenantId == fixture.CompanyB.Id);
    }

    private static async Task SetTenant(NpgsqlConnection connection, Guid tenant)
    {
        await using var command = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenant, true)", connection);
        command.Parameters.AddWithValue("tenant", tenant.ToString());
        await command.ExecuteNonQueryAsync();
    }
}
