using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.IntegrationTests;

public sealed class ShiftTests : IAsyncLifetime
{
    private readonly AccessFixture fixture = new() { PoolSize = 8 };
    private string A => $"/api/v1/tenants/{fixture.CompanyA.Id}";
    private string B => $"/api/v1/tenants/{fixture.CompanyB.Id}";
    public Task InitializeAsync() => fixture.InitializeAsync();
    public Task DisposeAsync() => fixture.DisposeAsync();
    private static async Task<T> Read<T>(HttpResponseMessage result)
    {
        Assert.True(result.IsSuccessStatusCode, $"{result.StatusCode}: {await result.Content.ReadAsStringAsync()}");
        return (await result.Content.ReadFromJsonAsync<T>())!;
    }
    private async Task<VehicleResponse> Vehicle(HttpClient client, string path, Guid unit, string plate = "JOR1A23") =>
        await Read<VehicleResponse>(await client.PostAsJsonAsync(path + "/vehicles", new CreateVehicleRequest("MOTO", plate, "motorcycle", unit)));
    private async Task LinkToB(Guid userId)
    {
        var role = (await fixture.OwnerB.GetFromJsonAsync<RoleResponse[]>(B + "/roles"))!.Single(r => r.Name == "Entregador");
        (await fixture.OwnerB.PostAsJsonAsync(B + "/members", new AddMemberRequest(userId, role.Id, false, [fixture.CompanyB.InitialUnitId]))).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Simultaneous_openings_in_different_companies_confirm_only_one_and_do_not_disclose_the_other()
    {
        await LinkToB(fixture.UserA);
        var va = await Vehicle(fixture.OwnerA, A, fixture.CompanyA.InitialUnitId);
        var vb = await Vehicle(fixture.OwnerB, B, fixture.CompanyB.InitialUnitId);
        var results = await Task.WhenAll(
            fixture.OwnerA.PostAsJsonAsync(A + "/shifts", new OpenShiftRequest(Guid.NewGuid(), va.UnitId, va.Id)),
            fixture.OwnerA.PostAsJsonAsync(B + "/shifts", new OpenShiftRequest(Guid.NewGuid(), vb.UnitId, vb.Id)));
        Assert.Single(results, r => r.IsSuccessStatusCode);
        var conflict = Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal("{\"code\":\"shift_unavailable\"}", await conflict.Content.ReadAsStringAsync());
        var active = await fixture.OwnerA.GetFromJsonAsync<ActiveShiftReference>("/api/v1/me/active-shift");
        Assert.NotNull(active);
        // If B won, its own tenant administrator may see B's operation, but never A's.
        if (active.TenantId == fixture.CompanyB.Id)
            Assert.Single((await fixture.OwnerB.GetFromJsonAsync<ShiftResponse[]>(B + "/shifts?unitId=" + vb.UnitId))!);
        else
            Assert.Empty((await fixture.OwnerB.GetFromJsonAsync<ShiftResponse[]>(B + "/shifts?unitId=" + vb.UnitId))!);
    }

    [Fact]
    public async Task Closing_keeps_exclusivity_until_central_confirmation_and_retries_preserve_one_history()
    {
        await LinkToB(fixture.UserA);
        var v = await Vehicle(fixture.OwnerA, A, fixture.CompanyA.InitialUnitId);
        var vb = await Vehicle(fixture.OwnerB, B, fixture.CompanyB.InitialUnitId);
        var request = new OpenShiftRequest(Guid.NewGuid(), v.UnitId, v.Id);
        var opened = await Read<ShiftResponse>(await fixture.OwnerA.PostAsJsonAsync(A + "/shifts", request));
        Assert.Equal(opened, await Read<ShiftResponse>(await fixture.OwnerA.PostAsJsonAsync(A + "/shifts", request)));
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(A + $"/shifts/{opened.Id}/confirm-close", new ConfirmShiftCloseRequest(opened.Version, true, null))).StatusCode);
        var closing = await Read<ShiftResponse>(await fixture.OwnerA.PostAsJsonAsync(A + $"/shifts/{opened.Id}/close-requests", new RequestShiftCloseRequest(opened.Version)));
        Assert.Equal("closing", closing.Status);
        Assert.Equal(closing, await Read<ShiftResponse>(await fixture.OwnerA.PostAsJsonAsync(A + $"/shifts/{opened.Id}/close-requests", new RequestShiftCloseRequest(opened.Version))));
        var next = new OpenShiftRequest(Guid.NewGuid(), vb.UnitId, vb.Id);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(B + "/shifts", next)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(A + $"/shifts/{opened.Id}/confirm-close", new ConfirmShiftCloseRequest(closing.Version, false, null))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(A + $"/shifts/{opened.Id}/confirm-close", new ConfirmShiftCloseRequest(1, true, null))).StatusCode);
        var closed = await Read<ShiftResponse>(await fixture.OwnerA.PostAsJsonAsync(A + $"/shifts/{opened.Id}/confirm-close", new ConfirmShiftCloseRequest(closing.Version, true, "Conferido")));
        Assert.Equal("closed", closed.Status); Assert.NotNull(closed.ClosedAt);
        Assert.Equal(closed, await Read<ShiftResponse>(await fixture.OwnerA.PostAsJsonAsync(A + "/shifts", request)));
        (await fixture.OwnerA.PostAsJsonAsync(B + "/shifts", next)).EnsureSuccessStatusCode();
        await using var db = fixture.OpenRuntimeContext(new TenantContext());
        await using var tx = await TenantTransaction.BeginAsync(db, fixture.UserA, default);
        await TenantTransaction.SelectTenantAsync(db, new TenantContext(), fixture.CompanyA.Id, fixture.UserA, default);
        Assert.Equal(3, await db.AuditEvents.IgnoreQueryFilters().CountAsync(e => e.EntityId == opened.Id));
    }

    [Fact]
    public async Task Vehicle_cannot_be_shared_moved_or_disabled_during_an_active_shift()
    {
        var v = await Vehicle(fixture.OwnerA, A, fixture.CompanyA.InitialUnitId);
        await LinkToB(fixture.UserA);
        var role = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(A + "/roles"))!.Single(r => r.Name == "Entregador");
        (await fixture.OwnerA.PostAsJsonAsync(A + "/members", new AddMemberRequest(fixture.UserB, role.Id, true, []))).EnsureSuccessStatusCode();
        var results = await Task.WhenAll(
            fixture.OwnerA.PostAsJsonAsync(A + "/shifts", new OpenShiftRequest(Guid.NewGuid(), v.UnitId, v.Id)),
            fixture.OwnerB.PostAsJsonAsync(A + "/shifts", new OpenShiftRequest(Guid.NewGuid(), v.UnitId, v.Id)));
        Assert.Single(results, r => r.IsSuccessStatusCode); Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Empty((await fixture.OwnerA.GetFromJsonAsync<ShiftVehicleResponse[]>(A + "/shifts/vehicles?unitId=" + v.UnitId))!);
        var other = await Read<UnitResponse>(await fixture.OwnerA.PostAsJsonAsync(A + "/units", new CreateUnitRequest("Outra", "Rua outra, 2")));
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PutAsJsonAsync(A + "/vehicles/" + v.Id, new UpdateVehicleRequest(v.Name, v.Plate, v.Type, v.UnitId, false, v.Version))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PutAsJsonAsync(A + "/vehicles/" + v.Id, new UpdateVehicleRequest(v.Name, v.Plate, v.Type, other.Id, true, v.Version))).StatusCode);
    }

    [Fact]
    public async Task Driver_is_limited_to_own_shift_authorized_branch_and_company()
    {
        var person = await fixture.NewUserAsync(); using var client = person.Client;
        var role = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(A + "/roles"))!.Single(r => r.Name == "Entregador");
        (await fixture.OwnerA.PostAsJsonAsync(A + "/members", new AddMemberRequest(person.Id, role.Id, false, [fixture.CompanyA.InitialUnitId]))).EnsureSuccessStatusCode();
        var v = await Vehicle(fixture.OwnerA, A, fixture.CompanyA.InitialUnitId);
        var other = await Read<UnitResponse>(await fixture.OwnerA.PostAsJsonAsync(A + "/units", new CreateUnitRequest("Outra", "Rua outra, 2")));
        var otherVehicle = await Vehicle(fixture.OwnerA, A, other.Id, "JOR1B23");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(A + "/shifts/vehicles?unitId=" + other.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(A + "/shifts", new OpenShiftRequest(Guid.NewGuid(), other.Id, otherVehicle.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(A + "/shifts", new OpenShiftRequest(Guid.NewGuid(), v.UnitId, otherVehicle.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(B + "/shifts", new OpenShiftRequest(Guid.NewGuid(), fixture.CompanyB.InitialUnitId, v.Id))).StatusCode);
        var shift = await Read<ShiftResponse>(await client.PostAsJsonAsync(A + "/shifts", new OpenShiftRequest(Guid.NewGuid(), v.UnitId, v.Id)));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(A + "/shifts?unitId=" + v.UnitId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(A + $"/shifts/{shift.Id}/confirm-close", new ConfirmShiftCloseRequest(shift.Version, true, null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.GetAsync(A + "/shifts?unitId=" + v.UnitId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.Platform.GetAsync(A + "/shifts?unitId=" + v.UnitId)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.OwnerB.GetAsync("/api/v1/me/active-shift")).StatusCode);
        Assert.NotNull(await client.GetFromJsonAsync<ActiveShiftReference>("/api/v1/me/active-shift"));
        var attendant = await fixture.NewUserAsync(); using var attendantClient = attendant.Client;
        var attendantRole = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(A + "/roles"))!.Single(r => r.Name == "Atendente");
        (await fixture.OwnerA.PostAsJsonAsync(A + "/members", new AddMemberRequest(attendant.Id, attendantRole.Id, false, [v.UnitId]))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await attendantClient.PostAsJsonAsync(A + "/shifts", new OpenShiftRequest(Guid.NewGuid(), v.UnitId, v.Id))).StatusCode);
        using var fresh = await fixture.LoginAsync((await GetEmail(person.Id))!);
        Assert.NotNull(await fresh.GetFromJsonAsync<ActiveShiftReference>("/api/v1/me/active-shift"));
    }
    private async Task<string?> GetEmail(Guid id)
    {
        await using var db = fixture.OpenRuntimeContext(new TenantContext());
        return await db.Users.Where(u => u.Id == id).Select(u => u.Email).SingleAsync();
    }

    [Fact]
    public async Task Central_can_request_and_confirm_closing_after_driver_membership_is_revoked()
    {
        var person = await fixture.NewUserAsync(); using var driver = person.Client;
        var role = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(A + "/roles"))!.Single(r => r.Name == "Entregador");
        var member = await Read<MemberResponse>(await fixture.OwnerA.PostAsJsonAsync(A + "/members", new AddMemberRequest(person.Id, role.Id, false, [fixture.CompanyA.InitialUnitId])));
        var v = await Vehicle(fixture.OwnerA, A, fixture.CompanyA.InitialUnitId);
        var shift = await Read<ShiftResponse>(await driver.PostAsJsonAsync(A + "/shifts", new OpenShiftRequest(Guid.NewGuid(), v.UnitId, v.Id)));
        (await fixture.OwnerA.DeleteAsync(A + "/members/" + member.Id)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await driver.PostAsJsonAsync(A + $"/shifts/{shift.Id}/close-requests", new RequestShiftCloseRequest(shift.Version))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.PostAsJsonAsync(B + $"/shifts/{shift.Id}/close-requests", new RequestShiftCloseRequest(shift.Version))).StatusCode);
        var closing = await Read<ShiftResponse>(await fixture.OwnerA.PostAsJsonAsync(A + $"/shifts/{shift.Id}/close-requests", new RequestShiftCloseRequest(shift.Version)));
        Assert.Equal("closing", closing.Status);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(A + "/shifts", new OpenShiftRequest(Guid.NewGuid(), v.UnitId, v.Id))).StatusCode);
        var closed = await Read<ShiftResponse>(await fixture.OwnerA.PostAsJsonAsync(A + $"/shifts/{shift.Id}/confirm-close", new ConfirmShiftCloseRequest(closing.Version, true, "Conferido pela central")));
        Assert.Equal("closed", closed.Status);
        (await fixture.OwnerA.PostAsJsonAsync(A + "/shifts", new OpenShiftRequest(Guid.NewGuid(), v.UnitId, v.Id))).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Rls_hides_other_companies_and_foreign_identity_is_rejected_by_composite_fk()
    {
        var v = await Vehicle(fixture.OwnerA, A, fixture.CompanyA.InitialUnitId);
        var shift = await Read<ShiftResponse>(await fixture.OwnerA.PostAsJsonAsync(A + "/shifts", new OpenShiftRequest(Guid.NewGuid(), v.UnitId, v.Id)));
        await using var connection = new NpgsqlConnection(fixture.RuntimeConnection);
        await connection.OpenAsync();
        Assert.Equal(0L, await new NpgsqlCommand("SELECT count(*) FROM operational_shifts", connection).ExecuteScalarAsync());
        await using var tx = await connection.BeginTransactionAsync();
        await using var select = new NpgsqlCommand("SELECT set_config('app.tenant_id', @t, true), set_config('app.user_id', @u, true)", connection, tx);
        select.Parameters.AddWithValue("t", fixture.CompanyB.Id.ToString()); select.Parameters.AddWithValue("u", fixture.UserB.ToString()); await select.ExecuteNonQueryAsync();
        Assert.Equal(0L, await new NpgsqlCommand("SELECT count(*) FROM operational_shifts", connection, tx).ExecuteScalarAsync());
        await tx.RollbackAsync();
        await using var tx2 = await connection.BeginTransactionAsync();
        await using var selectA = new NpgsqlCommand("SELECT set_config('app.tenant_id', @t, true), set_config('app.user_id', @u, true)", connection, tx2);
        selectA.Parameters.AddWithValue("t", fixture.CompanyA.Id.ToString()); selectA.Parameters.AddWithValue("u", fixture.UserA.ToString()); await selectA.ExecuteNonQueryAsync();
        await using var invalid = new NpgsqlCommand("UPDATE operational_shifts SET driver_user_id = @u WHERE id = @id", connection, tx2);
        invalid.Parameters.AddWithValue("u", fixture.UserB); invalid.Parameters.AddWithValue("id", shift.Id);
        var ex = await Assert.ThrowsAsync<PostgresException>(() => invalid.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, ex.SqlState);
    }
}
