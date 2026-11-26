using System.Net;
using System.Net.Http.Json;
using OnEntrega.Contracts.V1;

namespace OnEntrega.IntegrationTests;

public sealed class CompanyEditingTests(AccessFixture fixture) : IClassFixture<AccessFixture>
{
    [Fact]
    public async Task Platform_edits_company_details_with_version_and_preserves_units_and_memberships()
    {
        var created = await fixture.Platform.PostAsJsonAsync("/api/v1/platform/tenants",
            new CreateTenantRequest("Empresa editável", fixture.UserA, "Base original", "Rua original, 10", LegalName: "Empresa Original Ltda."));
        var company = (await created.Content.ReadFromJsonAsync<TenantResponse>())!;
        var path = $"/api/v1/platform/tenants/{company.Id}";
        using var anonymous = fixture.Anonymous();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.OwnerA.GetAsync(path)).StatusCode);
        var before = (await fixture.Platform.GetFromJsonAsync<PlatformTenantResponse>(path))!;
        var units = (await fixture.OwnerA.GetFromJsonAsync<UnitResponse[]>($"/api/v1/tenants/{company.Id}/units"))!;
        var members = (await fixture.OwnerA.GetFromJsonAsync<MemberResponse[]>($"/api/v1/tenants/{company.Id}/members"))!;
        var request = new UpdateTenantRequest("  Novo nome  ", "  Nova Razão Social Ltda.  ", true, before.Version);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.OwnerA.PutAsJsonAsync(path, request)).StatusCode);
        var response = await fixture.Platform.PutAsJsonAsync(path, request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = (await response.Content.ReadFromJsonAsync<PlatformTenantResponse>())!;
        Assert.Equal("NOVO NOME", saved.Name);
        Assert.Equal("NOVA RAZÃO SOCIAL LTDA.", saved.LegalName);
        Assert.Equal(before.Version + 1, saved.Version);
        Assert.Equal(units, (await fixture.OwnerA.GetFromJsonAsync<UnitResponse[]>($"/api/v1/tenants/{company.Id}/units"))!);
        var afterMembers = (await fixture.OwnerA.GetFromJsonAsync<MemberResponse[]>($"/api/v1/tenants/{company.Id}/members"))!;
        Assert.Equal(members.Select(m => m.Id), afterMembers.Select(m => m.Id));
        var conflict = await fixture.Platform.PutAsJsonAsync(path, request with { Name = "Não sobrescrever" });
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Contains("tenant_version_conflict", await conflict.Content.ReadAsStringAsync());
        Assert.Equal(saved, await fixture.Platform.GetFromJsonAsync<PlatformTenantResponse>(path));
        var me = (await fixture.OwnerA.GetFromJsonAsync<MeResponse>("/api/v1/me"))!;
        Assert.Equal(saved.Name, me.Tenants.Single(t => t.Id == company.Id).Name);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.Platform.GetAsync($"/api/v1/tenants/{company.Id}/units")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.Platform.PutAsJsonAsync($"/api/v1/platform/tenants/{Guid.NewGuid()}", request)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.Platform.GetAsync($"/api/v1/platform/tenants/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task Inactive_company_blocks_its_operation_and_can_be_reactivated_without_losing_membership()
    {
        var path = $"/api/v1/platform/tenants/{fixture.CompanyA.Id}";
        var company = (await fixture.Platform.GetFromJsonAsync<PlatformTenantResponse>(path))!;
        var response = await fixture.Platform.PutAsJsonAsync(path, new UpdateTenantRequest(company.Name, company.LegalName!, false, company.Version));
        var inactive = (await response.Content.ReadFromJsonAsync<PlatformTenantResponse>())!;
        Assert.False(inactive.IsActive);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.GetAsync($"/api/v1/tenants/{company.Id}/context")).StatusCode);
        var me = (await fixture.OwnerA.GetFromJsonAsync<MeResponse>("/api/v1/me"))!;
        Assert.DoesNotContain(me.Tenants, t => t.Id == company.Id);
        var directory = (await fixture.Platform.GetFromJsonAsync<TenantSummary[]>("/api/v1/platform/tenants"))!;
        Assert.Contains(directory, t => t.Id == company.Id && !t.IsActive);
        var restored = await fixture.Platform.PutAsJsonAsync(path, new UpdateTenantRequest(company.Name, company.LegalName!, true, inactive.Version));
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await fixture.OwnerA.GetAsync($"/api/v1/tenants/{company.Id}/context")).StatusCode);
    }

    [Theory]
    [InlineData(" ", "Razão válida", 1)]
    [InlineData("Nome válido", " ", 1)]
    [InlineData("Nome válido", "Razão válida", 0)]
    public async Task Company_edit_rejects_invalid_fields(string name, string legalName, long version)
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.Platform.PutAsJsonAsync($"/api/v1/platform/tenants/{fixture.CompanyB.Id}",
            new UpdateTenantRequest(name, legalName, true, version))).StatusCode);
    }
}
