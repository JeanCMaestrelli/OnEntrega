using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using OnEntrega.Contracts.V1;
using OnEntrega.Infrastructure.Authentication;

namespace OnEntrega.IntegrationTests;

public sealed class CompanyTeamRegistrationTests(AccessFixture fixture) : IClassFixture<AccessFixture>
{
    private const string Password = "Test-Only-Strong-Password-2026!";
    private string A => $"/api/v1/tenants/{fixture.CompanyA.Id}";
    private static int clientIp;
    private async Task<RoleResponse> Role(string name) =>
        (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(A + "/roles"))!.Single(r => r.Name == name);
    private async Task<bool> Exists(string phone)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().FindByNameAsync(phone) is not null;
    }
    private async Task<HttpClient> Login(string phone, string password = Password)
    {
        var client = fixture.Anonymous();
        client.DefaultRequestHeaders.Add("X-Test-Client-IP", $"10.76.0.{Interlocked.Increment(ref clientIp)}");
        var csrf = (await client.GetFromJsonAsync<AccessFixture.Csrf>("/api/v1/auth/csrf"))!;
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf.Token);
        var response = await client.PostAsJsonAsync("/api/v1/auth/company-login?useCookies=false", new CompanyLoginRequest(phone, password));
        response.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await response.Content.ReadFromJsonAsync<Token>())!.AccessToken);
        return client;
    }

    [Fact]
    public async Task Company_admin_can_create_another_admin_who_manages_units_and_registers_scoped_staff()
    {
        var admin = await Role("Administrador");
        var request = new CreateMemberRequest(" Gestor da central ", "(41) 97777-1101", Password, admin.Id, true, []);
        Assert.Equal(HttpStatusCode.Created, (await fixture.OwnerA.PostAsJsonAsync(A + "/members/register", request)).StatusCode);
        using var manager = await Login("41977771101");
        var me = (await manager.GetFromJsonAsync<MeResponse>("/api/v1/me"))!;
        Assert.False(me.IsPlatformAdmin); Assert.Equal("GESTOR DA CENTRAL", me.Name);
        Assert.Equal(fixture.CompanyA.Id, Assert.Single(me.Tenants).Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync("/api/v1/platform/users")).StatusCode);
        var newUnitResponse = await manager.PostAsJsonAsync(A + "/units", new CreateUnitRequest("Filial do gestor", "Rua filial, 100"));
        Assert.Equal(HttpStatusCode.Created, newUnitResponse.StatusCode);
        var unit = (await newUnitResponse.Content.ReadFromJsonAsync<UnitResponse>())!;
        var employee = request with { Name = " Entregador da filial ", PhoneNumber = "41977771102", RoleId = (await Role("Entregador")).Id, AllUnits = false, UnitIds = [unit.Id] };
        Assert.Equal(HttpStatusCode.Created, (await manager.PostAsJsonAsync(A + "/members/register", employee)).StatusCode);
        using var driver = await Login(employee.PhoneNumber);
        Assert.Equal(unit.Id, Assert.Single((await driver.GetFromJsonAsync<UnitResponse[]>(A + "/units"))!).Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await driver.PostAsJsonAsync(A + "/members/register", request with { PhoneNumber = "41977771103" })).StatusCode);
        Assert.False(await Exists("41977771103"));
        Assert.Equal(HttpStatusCode.NotFound, (await driver.GetAsync($"/api/v1/tenants/{fixture.CompanyB.Id}/units")).StatusCode);
    }

    [Fact]
    public async Task Invalid_role_unit_phone_or_password_does_not_leave_an_orphan_account()
    {
        var roleB = (await fixture.OwnerB.GetFromJsonAsync<RoleResponse[]>($"/api/v1/tenants/{fixture.CompanyB.Id}/roles"))![0];
        var request = new CreateMemberRequest("Pessoa inválida", "41977771104", Password, (await Role("Atendente")).Id, false, [fixture.CompanyA.InitialUnitId]);
        foreach (var invalid in new[] {
            request with { RoleId = roleB.Id },
            request with { UnitIds = [fixture.CompanyB.InitialUnitId] },
            request with { UnitIds = [] },
            request with { PhoneNumber = "419123" },
            request with { Name = " " },
            request with { Password = "abcdefghijkl" },
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(A + "/members/register", invalid)).StatusCode);
        Assert.False(await Exists(request.PhoneNumber));
        Assert.Equal(HttpStatusCode.Created, (await fixture.OwnerA.PostAsJsonAsync(A + "/members/register", request)).StatusCode);
    }

    [Fact]
    public async Task Existing_phone_is_never_overwritten_and_can_be_explicitly_linked_with_its_password_preserved()
    {
        var request = new CreateMemberRequest("Não substituir", "41900000002", "Other-Strong-Password-2026!", (await Role("Atendente")).Id, true, []);
        var response = await fixture.OwnerA.PostAsJsonAsync(A + "/members/register", request);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("member_phone_exists", await response.Content.ReadAsStringAsync());
        using var oldAccount = await Login(request.PhoneNumber);
        var before = (await oldAccount.GetFromJsonAsync<MeResponse>("/api/v1/me"))!;
        Assert.Equal("Responsável B", before.Name); Assert.Equal(fixture.CompanyB.Id, Assert.Single(before.Tenants).Id);
        var linked = await fixture.OwnerA.PostAsJsonAsync(A + "/members/by-phone", new AddMemberByPhoneRequest(request.PhoneNumber, request.RoleId, true, [], "Nome apenas na A"));
        Assert.Equal(HttpStatusCode.Created, linked.StatusCode);
        using var samePassword = await Login(request.PhoneNumber);
        var after = (await samePassword.GetFromJsonAsync<MeResponse>("/api/v1/me"))!;
        Assert.Equal(before.Name, after.Name); Assert.Equal(2, after.Tenants.Length);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(A + "/members/register", request)).StatusCode);
    }

    [Fact]
    public async Task Registration_requires_company_wide_management_and_never_grants_platform_access()
    {
        var request = new CreateMemberRequest("Pessoa protegida", "41977771105", Password, (await Role("Administrador")).Id, true, []);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.Platform.PostAsJsonAsync(A + "/members/register", request)).StatusCode);
        var person = await fixture.NewUserAsync(); using var client = person.Client;
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(A + "/members/register", request)).StatusCode);
        (await fixture.OwnerA.PostAsJsonAsync(A + "/members", new AddMemberRequest(person.Id, request.RoleId, false, [fixture.CompanyA.InitialUnitId]))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(A + "/members/register", request)).StatusCode);
        Assert.False(await Exists(request.PhoneNumber));
    }
    private sealed record Token(string AccessToken);
}
