using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using OnEntrega.Application.Access;
using OnEntrega.Domain.Access;
using OnEntrega.Infrastructure.Persistence;
using OnEntrega.Contracts.V1;
using OnEntrega.Infrastructure.Authentication;
using static OnEntrega.IntegrationTests.MapRealtimeTests;

namespace OnEntrega.IntegrationTests;

public sealed class DriverLocationRealtimeTests : IAsyncLifetime
{
    private readonly AccessFixture fixture = new();
    private string Root => $"/api/v1/tenants/{fixture.CompanyA.Id}";
    private string Path(Guid shift) => Root + $"/shifts/{shift}/location-live";
    public Task InitializeAsync() => fixture.InitializeAsync();
    public Task DisposeAsync() => fixture.DisposeAsync();
    private static async Task<T> Read<T>(HttpResponseMessage response)
    { response.EnsureSuccessStatusCode(); return (await response.Content.ReadFromJsonAsync<T>())!; }
    private async Task<ShiftResponse> Shift(HttpClient driver)
    {
        var vehicle = await Read<VehicleResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/vehicles",
            new CreateVehicleRequest("MOTO LIVE", "LIV1A23", "motorcycle", fixture.CompanyA.InitialUnitId)));
        return await Read<ShiftResponse>(await driver.PostAsJsonAsync(Root + "/shifts", new OpenShiftRequest(Guid.NewGuid(), vehicle.UnitId, vehicle.Id)));
    }
    private async Task<MapSocket> Connect(HttpClient client, string path, bool central = false)
    {
        var connector = fixture.Factory.Server.CreateWebSocketClient();
        connector.ConfigureRequest = r => r.Headers.Authorization = client.DefaultRequestHeaders.Authorization!.ToString();
        var socket = new MapSocket(await connector.ConnectAsync(new Uri("wss://localhost" + path), CancellationToken.None));
        await socket.Handshake(central);
        return socket;
    }

    [Fact]
    public async Task App_positions_reach_the_map_immediately_and_HTTP_contingency_is_monotonic()
    {
        var shift = await Shift(fixture.OwnerA);
        using var app = await Connect(fixture.OwnerA, Path(shift.Id));
        using var central = await Connect(fixture.OwnerA, Root + "/operation-map/live?unitId=" + shift.UnitId, true);
        var fix = new ReportPositionRequest(-25.4, -49.2, 7, DateTimeOffset.UtcNow, true);
        foreach (var value in new[] { fix, fix with { Latitude = -25.41, CapturedAt = fix.CapturedAt.AddSeconds(1) } })
        {
            Assert.True((await app.Report(value)).GetProperty("result").GetProperty("accepted").GetBoolean());
            var update = (await central.Event()).GetProperty("arguments")[0];
            Assert.Equal(value.Latitude, update.GetProperty("position").GetProperty("latitude").GetDouble());
            var snapshot = (await fixture.OwnerA.GetFromJsonAsync<OperationMapResponse>(Root + "/operation-map"))!;
            Assert.Equal(value.Latitude, Assert.Single(snapshot.Drivers).Position!.Latitude);
        }
        Assert.False((await app.Report(fix)).GetProperty("result").GetProperty("accepted").GetBoolean());
        var duplicate = await Read<JsonElement>(await fixture.OwnerA.PutAsJsonAsync(Root + $"/shifts/{shift.Id}/position", fix));
        Assert.False(duplicate.GetProperty("accepted").GetBoolean());
        Assert.Contains("location_invalid", (await app.Report(fix with { Latitude = 91 })).GetProperty("error").GetString());
        Assert.Contains("location_invalid", (await app.Report(fix with { CapturedAt = fix.CapturedAt.AddMinutes(-3) })).GetProperty("error").GetString());
        var current = (await fixture.OwnerA.GetFromJsonAsync<ShiftResponse>(Root + "/shifts/mine"))!;
        Assert.Equal(shift.Version, current.Version);
        await central.NoEvent();
    }

    [Fact]
    public async Task Only_bearer_owner_of_an_active_shift_can_open_the_sender_channel()
    {
        var shift = await Shift(fixture.OwnerA);
        using var anonymous = fixture.Anonymous();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Path(shift.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.OwnerB.GetAsync(Path(shift.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.OwnerA.GetAsync(Path(Guid.NewGuid()))).StatusCode);
        var other = await fixture.NewUserAsync(); using var driver = other.Client;
        var role = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!.Single(r => r.Name == "Entregador");
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(other.Id, role.Id, false, [shift.UnitId]))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await driver.GetAsync(Path(shift.Id))).StatusCode);
        using var cookie = await fixture.LoginAsync("owner-a@test.invalid", cookies: true);
        Assert.Equal(HttpStatusCode.Unauthorized, (await cookie.GetAsync(Path(shift.Id))).StatusCode);
        using var request = new HttpRequestMessage(HttpMethod.Get, Path(shift.Id));
        request.Headers.Add("Origin", "https://untrusted.invalid");
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.OwnerA.SendAsync(request)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Path(shift.Id) + "?access_token="
            + fixture.OwnerA.DefaultRequestHeaders.Authorization!.Parameter)).StatusCode);
    }

    [Theory]
    [InlineData("membership")]
    [InlineData("unit")]
    [InlineData("identity")]
    [InlineData("password")]
    [InlineData("permission")]
    [InlineData("closed")]
    public async Task Every_message_rechecks_access_even_while_the_socket_remains_open(string change)
    {
        var person = await fixture.NewUserAsync(); using var driver = person.Client;
        var role = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!.Single(r => r.Name == "Entregador");
        var member = await Read<MemberResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/members",
            new AddMemberRequest(person.Id, role.Id, false, [fixture.CompanyA.InitialUnitId])));
        var shift = await Shift(driver);
        using var app = await Connect(driver, Path(shift.Id));
        if (change == "membership") (await fixture.OwnerA.DeleteAsync(Root + "/members/" + member.Id)).EnsureSuccessStatusCode();
        else if (change == "unit")
        {
            var unit = await Read<UnitResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("OUTRA BASE", "RUA TESTE, 20")));
            (await fixture.OwnerA.PutAsJsonAsync(Root + "/members/" + member.Id,
                new UpdateMemberRequest("ENTREGADOR", role.Id, false, [unit.Id], member.Version))).EnsureSuccessStatusCode();
        }
        else if (change == "permission")
        {
            var tenant = new TenantContext();
            await using var db = fixture.OpenRuntimeContext(tenant);
            await using var tx = await TenantTransaction.BeginAsync(db, fixture.UserA, CancellationToken.None);
            await TenantTransaction.SelectTenantAsync(db, tenant, fixture.CompanyA.Id, fixture.UserA, CancellationToken.None);
            await db.RolePermissions.Where(p => p.RoleId == role.Id && p.Permission == Permissions.ShiftsOperate).ExecuteDeleteAsync();
            await tx.CommitAsync();
        }
        else if (change == "closed")
        {
            var closing = await Read<ShiftResponse>(await driver.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/close-requests", new RequestShiftCloseRequest(shift.Version)));
            (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/confirm-close", new ConfirmShiftCloseRequest(closing.Version, true, "CONFERIDO"))).EnsureSuccessStatusCode();
        }
        else
        {
            using var scope = fixture.Factory.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = (await users.FindByIdAsync(person.Id.ToString()))!;
            if (change == "identity") { user.IsActive = false; Assert.True((await users.UpdateAsync(user)).Succeeded); }
            else Assert.True((await users.UpdateSecurityStampAsync(user)).Succeeded);
        }
        Assert.Contains("location_access_denied", (await app.Report(new(-25.4, -49.2, 8, DateTimeOffset.UtcNow))).GetProperty("error").GetString());
        var snapshot = (await fixture.OwnerA.GetFromJsonAsync<OperationMapResponse>(Root + "/operation-map"))!;
        Assert.All(snapshot.Drivers, d => Assert.Null(d.Position));
    }
}
