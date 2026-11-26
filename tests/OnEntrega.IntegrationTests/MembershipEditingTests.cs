using System.Net;
using System.Net.Http.Json;
using OnEntrega.Contracts.V1;

namespace OnEntrega.IntegrationTests;

public sealed class MembershipEditingTests(AccessFixture fixture) : IClassFixture<AccessFixture>
{
    private string A => $"/api/v1/tenants/{fixture.CompanyA.Id}";
    private string B => $"/api/v1/tenants/{fixture.CompanyB.Id}";
    private async Task<MemberResponse> Add(HttpClient owner, string path, Guid userId, Guid roleId, string name)
    {
        (await owner.PostAsJsonAsync(path + "/members", new AddMemberRequest(userId, roleId, true, [], name))).EnsureSuccessStatusCode();
        return (await owner.GetFromJsonAsync<MemberResponse[]>(path + "/members"))!.Single(m => m.UserId == userId);
    }

    [Fact]
    public async Task Editing_membership_changes_company_name_role_and_units_without_changing_global_identity_or_another_company()
    {
        var person = await fixture.NewUserAsync(); using var client = person.Client;
        var identity = (await client.GetFromJsonAsync<MeResponse>("/api/v1/me"))!;
        var rolesA = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(A + "/roles"))!;
        var rolesB = (await fixture.OwnerB.GetFromJsonAsync<RoleResponse[]>(B + "/roles"))!;
        var attendant = rolesA.Single(r => r.Name == "Atendente");
        var member = await Add(fixture.OwnerA, A, person.Id, attendant.Id, " Funcionário da A ");
        var other = await Add(fixture.OwnerB, B, person.Id, rolesB.Single(r => r.Name == "Atendente").Id, "Funcionário da B");
        Assert.Equal("FUNCIONÁRIO DA A", member.Name);
        var unitResponse = await fixture.OwnerA.PostAsJsonAsync(A + "/units", new CreateUnitRequest("Segunda base", "Rua segunda, 2"));
        var unit = (await unitResponse.Content.ReadFromJsonAsync<UnitResponse>())!;
        var request = new UpdateMemberRequest(" Nome editado ", rolesA.Single(r => r.Name == "Entregador").Id, false, [unit.Id], member.Version);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(A + $"/members/{member.Id}", request)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.PutAsJsonAsync(B + $"/members/{member.Id}", request)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.OwnerA.PutAsJsonAsync(A + $"/members/{member.Id}", request)).StatusCode);
        var updated = (await fixture.OwnerA.GetFromJsonAsync<MemberResponse[]>(A + "/members"))!.Single(m => m.Id == member.Id);
        Assert.Equal("NOME EDITADO", updated.Name);
        Assert.Equal(new[] { "Entregador" }, updated.RoleNames!);
        Assert.Equal(new[] { unit.Id }, updated.UnitIds!);
        Assert.False(updated.AllUnits);
        Assert.Equal(member.Version + 1, updated.Version);
        Assert.Equal(unit.Id, Assert.Single((await client.GetFromJsonAsync<UnitResponse[]>(A + "/units"))!).Id);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PutAsJsonAsync(A + $"/members/{member.Id}", request)).StatusCode);
        var globalAfter = (await client.GetFromJsonAsync<MeResponse>("/api/v1/me"))!;
        Assert.Equal(identity.Name, globalAfter.Name); Assert.Equal(identity.PhoneNumber, globalAfter.PhoneNumber);
        var otherAfter = (await fixture.OwnerB.GetFromJsonAsync<MemberResponse[]>(B + "/members"))!.Single(m => m.Id == other.Id);
        Assert.Equal(other.Name, otherAfter.Name); Assert.Equal(other.Version, otherAfter.Version);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PutAsJsonAsync(A + $"/members/{member.Id}", request with { ExpectedVersion = updated.Version, RoleId = rolesB[0].Id })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PutAsJsonAsync(A + $"/members/{member.Id}", request with { ExpectedVersion = updated.Version, UnitIds = [fixture.CompanyB.InitialUnitId] })).StatusCode);
        var adminRequest = request with { ExpectedVersion = updated.Version, RoleId = rolesA.Single(r => r.Name == "Administrador").Id, AllUnits = true, UnitIds = [] };
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.OwnerA.PutAsJsonAsync(A + $"/members/{member.Id}", adminRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(A + "/roles")).StatusCode);
    }

    [Fact]
    public async Task Own_company_name_can_change_but_own_permissions_and_unit_scope_cannot()
    {
        var member = (await fixture.OwnerA.GetFromJsonAsync<MemberResponse[]>(A + "/members"))!.Single(m => m.UserId == fixture.UserA);
        var roles = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(A + "/roles"))!;
        var request = new UpdateMemberRequest("Meu nome na empresa", roles.Single(r => r.Name == "Administrador").Id, true, [], member.Version);
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.OwnerA.PutAsJsonAsync(A + $"/members/{member.Id}", request)).StatusCode);
        var updated = (await fixture.OwnerA.GetFromJsonAsync<MemberResponse[]>(A + "/members"))!.Single(m => m.Id == member.Id);
        Assert.Equal("MEU NOME NA EMPRESA", updated.Name);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PutAsJsonAsync(A + $"/members/{member.Id}", request with { ExpectedVersion = updated.Version, RoleId = roles.Single(r => r.Name == "Atendente").Id })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PutAsJsonAsync(A + $"/members/{member.Id}", request with { ExpectedVersion = updated.Version, AllUnits = false, UnitIds = [fixture.CompanyA.InitialUnitId] })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await fixture.OwnerA.GetAsync(A + "/roles")).StatusCode);
    }

    [Fact]
    public async Task Revoked_memberships_cannot_be_edited_or_reactivated_by_editing()
    {
        var person = await fixture.NewUserAsync(); using var client = person.Client;
        var role = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(A + "/roles"))![0];
        var member = await Add(fixture.OwnerA, A, person.Id, role.Id, "Revogado teste");
        (await fixture.OwnerA.DeleteAsync(A + $"/members/{member.Id}")).EnsureSuccessStatusCode();
        var response = await fixture.OwnerA.PutAsJsonAsync(A + $"/members/{member.Id}", new UpdateMemberRequest("Reativar indevidamente", role.Id, true, [], member.Version));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var after = (await fixture.OwnerA.GetFromJsonAsync<MemberResponse[]>(A + "/members"))!.Single(m => m.Id == member.Id);
        Assert.False(after.IsActive); Assert.Equal(member.Version + 1, after.Version);
    }
}
