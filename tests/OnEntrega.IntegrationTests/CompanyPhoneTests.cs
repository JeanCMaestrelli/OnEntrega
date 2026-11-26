using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using OnEntrega.Contracts.V1;
using OnEntrega.Infrastructure.Authentication;

namespace OnEntrega.IntegrationTests;

public sealed class CompanyPhoneTests(AccessFixture fixture) : IClassFixture<AccessFixture>
{
    private const string Password = "Test-Only-Strong-Password-2026!";
    private static int sequence = 1;
    private HttpClient Client()
    {
        var client = fixture.Anonymous();
        client.DefaultRequestHeaders.Add("X-Test-Client-IP", $"10.60.0.{Interlocked.Increment(ref sequence)}");
        return client;
    }
    private async Task<UserResponse> Create(string name, string phone)
    {
        var response = await fixture.Platform.PostAsJsonAsync("/api/v1/platform/users", new CreateCompanyUserRequest(name, phone, Password));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<UserResponse>())!;
    }
    private static async Task<HttpResponseMessage> Login(HttpClient client, string phone, bool cookies = true)
    {
        var csrf = (await client.GetFromJsonAsync<AccessFixture.Csrf>("/api/v1/auth/csrf"))!;
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf.Token);
        return await client.PostAsJsonAsync($"/api/v1/auth/company-login?useCookies={cookies.ToString().ToLowerInvariant()}", new { phoneNumber = phone, password = Password });
    }

    [Fact]
    public async Task Legacy_email_identifies_incomplete_profiles_until_name_and_phone_are_completed()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var old = new AppUser { Id = Guid.NewGuid(), Email = "antigo@test.invalid", UserName = "antigo@test.invalid" };
        Assert.True((await users.CreateAsync(old, Password)).Succeeded);
        var before = (await fixture.Platform.GetFromJsonAsync<PlatformUserResponse[]>("/api/v1/platform/users"))!;
        Assert.Equal(old.Email, before.Single(u => u.Id == old.Id).Email);
        var updated = await fixture.Platform.PutAsJsonAsync($"/api/v1/platform/users/{old.Id}", new UpdateCompanyUserRequest("Pessoa Antiga", "41988880016"));
        updated.EnsureSuccessStatusCode();
        using var client = Client();
        Assert.Equal(HttpStatusCode.OK, (await Login(client, "41988880016")).StatusCode);
        var me = (await client.GetFromJsonAsync<MeResponse>("/api/v1/me"))!;
        Assert.Equal(old.Id, me.Id);
        Assert.Equal("PESSOA ANTIGA", me.Name);
        Assert.Null(me.Email);
    }

    [Fact]
    public async Task Name_and_phone_replace_email_and_duplicate_masked_phone_is_rejected()
    {
        var person = await Create("  Maria Silva  ", "(41) 98888-0011");
        Assert.Equal("MARIA SILVA", person.Name);
        Assert.Equal("41988880011", person.PhoneNumber);
        Assert.Null(person.Email);
        var duplicate = await fixture.Platform.PostAsJsonAsync("/api/v1/platform/users", new CreateCompanyUserRequest("Outra pessoa", "41988880011", Password));
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
        var search = (await fixture.Platform.GetFromJsonAsync<PlatformUserResponse[]>("/api/v1/platform/users?search=MARIA SILVA"))!;
        Assert.Equal(person.Id, Assert.Single(search).Id);
        var byPhone = (await fixture.Platform.GetFromJsonAsync<PlatformUserResponse[]>("/api/v1/platform/users?search=(41)%2098888-0011"))!;
        Assert.Equal(person.Id, Assert.Single(byPhone).Id);
        Assert.Empty(search[0].Companies);
    }

    [Theory]
    [InlineData(" ", "41988880012")]
    [InlineData("Pessoa", "4188880012")]
    [InlineData("Pessoa", "00988880012")]
    [InlineData("Pessoa", "abc41988880012")]
    public async Task Invalid_name_or_cellphone_is_rejected(string name, string phone)
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.Platform.PostAsJsonAsync("/api/v1/platform/users", new CreateCompanyUserRequest(name, phone, Password))).StatusCode);
    }

    [Fact]
    public async Task Company_login_supports_cookie_and_bearer_and_inactive_users_cannot_sign_in()
    {
        var person = await Create("Pedro Silva", "41988880013");
        using var client = Client();
        Assert.Equal(HttpStatusCode.OK, (await Login(client, "(41) 98888-0013")).StatusCode);
        var me = (await client.GetFromJsonAsync<MeResponse>("/api/v1/me"))!;
        Assert.Equal(person.Name, me.Name);
        Assert.False(me.IsPlatformAdmin);
        Assert.Empty(me.Tenants);
        using var bearer = Client();
        var response = await Login(bearer, person.PhoneNumber!, false);
        response.EnsureSuccessStatusCode();
        var token = (await response.Content.ReadFromJsonAsync<Token>())!;
        bearer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await bearer.GetAsync("/api/v1/me")).StatusCode);
        using var scope = fixture.Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = (await users.FindByIdAsync(person.Id.ToString()))!;
        user.IsActive = false;
        Assert.True((await users.UpdateAsync(user)).Succeeded);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await bearer.GetAsync("/api/v1/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(client, person.PhoneNumber!)).StatusCode);
    }

    [Fact]
    public async Task Completing_an_existing_profile_keeps_password_and_company_membership()
    {
        var path = $"/api/v1/platform/users/{fixture.UserA}";
        var update = new UpdateCompanyUserRequest("Responsável atualizado", "41988880014");
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.OwnerB.PutAsJsonAsync(path, update)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await fixture.Platform.PutAsJsonAsync(path, update)).StatusCode);
        using var client = Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(client, "41900000001")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Login(client, update.PhoneNumber)).StatusCode);
        var me = (await client.GetFromJsonAsync<MeResponse>("/api/v1/me"))!;
        Assert.Equal(fixture.UserA, me.Id);
        Assert.Equal(fixture.CompanyA.Id, Assert.Single(me.Tenants).Id);
        Assert.Equal(update.Name.ToUpperInvariant(), me.Name);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.Platform.PutAsJsonAsync(path, update with { PhoneNumber = "41900000002" })).StatusCode);
        var platform = (await fixture.Platform.GetFromJsonAsync<MeResponse>("/api/v1/me"))!;
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.Platform.PutAsJsonAsync($"/api/v1/platform/users/{platform.Id}", update)).StatusCode);
    }

    [Fact]
    public async Task Phone_binding_requires_company_admin_and_does_not_allow_self_binding()
    {
        var person = await Create("Pessoa da equipe", "41988880015");
        using var client = Client();
        (await Login(client, person.PhoneNumber!)).EnsureSuccessStatusCode();
        var path = $"/api/v1/tenants/{fixture.CompanyB.Id}";
        var role = (await fixture.OwnerB.GetFromJsonAsync<RoleResponse[]>(path + "/roles"))![0];
        var request = new AddMemberByPhoneRequest("(41) 98888-0015", role.Id, true, []);
        var csrf = (await client.GetFromJsonAsync<AccessFixture.Csrf>("/api/v1/auth/csrf"))!;
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN"); client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf.Token);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(path + "/members/by-phone", request)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await fixture.OwnerB.PostAsJsonAsync(path + "/members/by-phone", request)).StatusCode);
        var members = (await fixture.OwnerB.GetFromJsonAsync<MemberResponse[]>(path + "/members"))!;
        Assert.Equal(person.Name, members.Single(m => m.UserId == person.Id).Name);
    }

    [Fact]
    public async Task Phone_login_keeps_the_five_requests_per_ip_limit()
    {
        using var client = Client();
        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.Unauthorized, (await Login(client, "41999999999")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Login(client, "41999999999")).StatusCode);
    }
    private sealed record Token(string AccessToken);
}
