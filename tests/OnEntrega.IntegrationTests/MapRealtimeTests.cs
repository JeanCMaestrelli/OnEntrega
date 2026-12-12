using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using OnEntrega.Contracts.V1;
using OnEntrega.Infrastructure.Authentication;

namespace OnEntrega.IntegrationTests;

public sealed class MapRealtimeTests : IAsyncLifetime
{
    private readonly AccessFixture fixture = new();
    private string Root => $"/api/v1/tenants/{fixture.CompanyA.Id}";
    private string Live(Guid tenant, Guid unit) => $"/api/v1/tenants/{tenant}/operation-map/live?unitId={unit}";
    public Task InitializeAsync() => fixture.InitializeAsync();
    public Task DisposeAsync() => fixture.DisposeAsync();
    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
    private async Task<ShiftResponse> Shift()
    {
        var vehicle = await Read<VehicleResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/vehicles",
            new CreateVehicleRequest("MOTO REALTIME", "REA1A23", "motorcycle", fixture.CompanyA.InitialUnitId)));
        return await Read<ShiftResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/shifts",
            new OpenShiftRequest(Guid.NewGuid(), vehicle.UnitId, vehicle.Id)));
    }
    private async Task<MapSocket> Connect(HttpClient client, Guid tenant, Guid unit)
    {
        var socket = fixture.Factory.Server.CreateWebSocketClient();
        socket.ConfigureRequest = request => request.Headers.Authorization = client.DefaultRequestHeaders.Authorization!.ToString();
        var connection = new MapSocket(await socket.ConnectAsync(new Uri("wss://localhost" + Live(tenant, unit)), CancellationToken.None));
        await connection.Handshake();
        return connection;
    }
    private async Task<(HttpClient Client, MemberResponse Member, RoleResponse[] Roles)> Viewer(Guid unit)
    {
        var person = await fixture.NewUserAsync();
        var roles = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!;
        var member = await Read<MemberResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/members",
            new AddMemberRequest(person.Id, roles.Single(r => r.Name == "Administrador").Id, false, [unit])));
        return (person.Client, member, roles);
    }

    [Fact]
    public async Task Hub_rejects_anonymous_foreign_company_foreign_unit_missing_permissions_and_cross_origin()
    {
        var unit = fixture.CompanyA.InitialUnitId;
        var path = Live(fixture.CompanyA.Id, unit);
        using var anonymous = fixture.Anonymous();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.OwnerB.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.OwnerA.GetAsync(Live(fixture.CompanyA.Id, fixture.CompanyB.InitialUnitId))).StatusCode);
        var other = await Read<UnitResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("OUTRA BASE", "RUA TESTE, 20")));
        var viewer = await Viewer(other.Id); using var client = viewer.Client;
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(path)).StatusCode);
        var driver = await fixture.NewUserAsync(); using var driverClient = driver.Client;
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(driver.Id,
            viewer.Roles.Single(r => r.Name == "Entregador").Id, false, [unit]))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await driverClient.GetAsync(path)).StatusCode);
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("Origin", "https://untrusted.invalid");
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.OwnerA.SendAsync(request)).StatusCode);
        // Query-string credentials are not enabled for this cookie-based browser hub.
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path + "&access_token="
            + fixture.OwnerA.DefaultRequestHeaders.Authorization!.Parameter)).StatusCode);
    }

    [Fact]
    public async Task Cookie_negotiation_keeps_csrf_and_origin_protection()
    {
        using var client = await fixture.LoginAsync("owner-a@test.invalid", cookies: true);
        var path = Root + "/operation-map/live/negotiate?negotiateVersion=1&unitId=" + fixture.CompanyA.InitialUnitId;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(path, null)).StatusCode);
        var csrf = (await client.GetFromJsonAsync<AccessFixture.Csrf>("/api/v1/auth/csrf"))!;
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf.Token);
        (await client.PostAsync(path, null)).EnsureSuccessStatusCode();
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Add("Origin", "https://untrusted.invalid");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Committed_positions_reach_only_the_authorized_company_and_unit_without_replaying_old_fixes()
    {
        var shift = await Shift();
        var other = await Read<UnitResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("OUTRA BASE", "RUA TESTE, 20")));
        using var own = await Connect(fixture.OwnerA, fixture.CompanyA.Id, shift.UnitId);
        using var otherUnit = await Connect(fixture.OwnerA, fixture.CompanyA.Id, other.Id);
        using var otherCompany = await Connect(fixture.OwnerB, fixture.CompanyB.Id, fixture.CompanyB.InitialUnitId);
        var position = new ReportPositionRequest(-25.43, -49.27, 8, DateTimeOffset.UtcNow, true);
        var path = Root + $"/shifts/{shift.Id}/position";
        (await fixture.OwnerA.PutAsJsonAsync(path, position)).EnsureSuccessStatusCode();
        var message = await own.Event();
        Assert.Equal("PositionUpdated", message.GetProperty("target").GetString());
        var update = message.GetProperty("arguments")[0].Deserialize<MapPositionUpdate>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(fixture.CompanyA.Id, update.TenantId); Assert.Equal(shift.UnitId, update.UnitId);
        Assert.Equal(shift.Id, update.ShiftId); Assert.Equal(position.Latitude, update.Position.Latitude);
        var snapshot = (await fixture.OwnerA.GetFromJsonAsync<OperationMapResponse>(Root + "/operation-map"))!;
        Assert.Equal(update.Position, Assert.Single(snapshot.Drivers).Position);
        var duplicate = await Read<JsonElement>(await fixture.OwnerA.PutAsJsonAsync(path, position));
        Assert.False(duplicate.GetProperty("accepted").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PutAsJsonAsync(path, position with { Latitude = 91 })).StatusCode);
        await own.NoEvent(); await otherUnit.NoEvent(); await otherCompany.NoEvent();
    }

    [Theory]
    [InlineData("membership")]
    [InlineData("unit")]
    [InlineData("permission")]
    [InlineData("identity")]
    [InlineData("password")]
    public async Task Open_connections_stop_receiving_positions_when_access_changes(string change)
    {
        var shift = await Shift();
        var viewer = await Viewer(shift.UnitId); using var client = viewer.Client;
        using var connection = await Connect(client, fixture.CompanyA.Id, shift.UnitId);
        if (change == "membership") (await fixture.OwnerA.DeleteAsync(Root + "/members/" + viewer.Member.Id)).EnsureSuccessStatusCode();
        else if (change is "identity" or "password")
        {
            using var scope = fixture.Factory.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = (await users.FindByIdAsync(viewer.Member.UserId.ToString()))!;
            if (change == "identity") { user.IsActive = false; Assert.True((await users.UpdateAsync(user)).Succeeded); }
            else Assert.True((await users.UpdateSecurityStampAsync(user)).Succeeded);
        }
        else
        {
            var other = await Read<UnitResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("OUTRA BASE", "RUA TESTE, 20")));
            var role = viewer.Roles.Single(r => r.Name == (change == "permission" ? "Entregador" : "Administrador"));
            (await fixture.OwnerA.PutAsJsonAsync(Root + "/members/" + viewer.Member.Id, new UpdateMemberRequest(
                "OPERADOR MAPA", role.Id, false, [change == "unit" ? other.Id : shift.UnitId], viewer.Member.Version))).EnsureSuccessStatusCode();
        }
        (await fixture.OwnerA.PutAsJsonAsync(Root + $"/shifts/{shift.Id}/position",
            new ReportPositionRequest(-25.44, -49.28, 9, DateTimeOffset.UtcNow, true))).EnsureSuccessStatusCode();
        Assert.Equal("AccessChanged", (await connection.Event()).GetProperty("target").GetString());
        await connection.NoEvent();
        // Password changes now invalidate the HTTP session before hub authorization too.
        Assert.Equal(change is "identity" or "password" ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden,
            (await client.GetAsync(Live(fixture.CompanyA.Id, shift.UnitId))).StatusCode);
    }

    internal sealed class MapSocket(WebSocket socket) : IDisposable
    {
        private string pending = "";
        public async Task Handshake(bool subscribed = true)
        {
            await socket.SendAsync(Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}\u001e"), WebSocketMessageType.Text, true, CancellationToken.None);
            Assert.False((await Frame()).TryGetProperty("error", out _));
            if (subscribed) Assert.Equal("Subscribed", (await Event()).GetProperty("target").GetString());
        }
        public async Task<JsonElement> Report(ReportPositionRequest position)
        {
            var id = Guid.NewGuid().ToString();
            await socket.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
            { type = 1, invocationId = id, target = "ReportPosition", arguments = new[] { position } },
                new JsonSerializerOptions(JsonSerializerDefaults.Web)) + '\u001e'), WebSocketMessageType.Text, true, CancellationToken.None);
            var reply = await Event();
            Assert.Equal(3, reply.GetProperty("type").GetInt32());
            Assert.Equal(id, reply.GetProperty("invocationId").GetString());
            return reply;
        }
        private async Task<JsonElement> Frame(int timeout = 5000)
        {
            using var cancellation = new CancellationTokenSource(timeout);
            var buffer = new byte[4096];
            while (!pending.Contains('\u001e'))
            {
                var result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellation.Token);
                if (result.MessageType == WebSocketMessageType.Close) throw new InvalidOperationException("Hub closed unexpectedly.");
                pending += Encoding.UTF8.GetString(buffer, 0, result.Count);
            }
            var end = pending.IndexOf('\u001e');
            var json = pending[..end]; pending = pending[(end + 1)..];
            return JsonSerializer.Deserialize<JsonElement>(json);
        }
        public async Task<JsonElement> Event(int timeout = 5000)
        {
            while (true)
            {
                var message = await Frame(timeout);
                if (message.TryGetProperty("type", out var type) && type.GetInt32() == 6) continue;
                return message;
            }
        }
        public async Task NoEvent() => await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await Event(200));
        public void Dispose() => socket.Dispose();
    }
}
