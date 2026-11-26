using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.IntegrationTests;

public sealed class VehicleTests(AccessFixture fixture) : IClassFixture<AccessFixture>
{
    private string A => $"/api/v1/tenants/{fixture.CompanyA.Id}";
    private string B => $"/api/v1/tenants/{fixture.CompanyB.Id}";
    private async Task<VehicleResponse> Create(string plate, Guid? unit = null, HttpClient? owner = null, string? path = null)
    {
        var response = await (owner ?? fixture.OwnerA).PostAsJsonAsync((path ?? A) + "/vehicles", new CreateVehicleRequest(" Moto azul ", plate, "motorcycle", unit ?? fixture.CompanyA.InitialUnitId));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<VehicleResponse>())!;
    }

    [Fact]
    public async Task Vehicles_normalize_plate_and_name_preserve_identity_and_detect_concurrent_edits()
    {
        var vehicle = await Create("abc-1234");
        Assert.Equal("MOTO AZUL", vehicle.Name); Assert.Equal("ABC-1234", vehicle.Plate);
        var request = new UpdateVehicleRequest(" Caminhonete branca ", "abc1d23", "pickup", vehicle.UnitId, false, vehicle.Version);
        var response = await fixture.OwnerA.PutAsJsonAsync(A + "/vehicles/" + vehicle.Id, request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.Content.ReadFromJsonAsync<VehicleResponse>())!;
        Assert.Equal(vehicle.Id, updated.Id); Assert.Equal("CAMINHONETE BRANCA", updated.Name);
        Assert.Equal("ABC1D23", updated.Plate); Assert.False(updated.IsActive); Assert.Equal(vehicle.Version + 1, updated.Version);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PutAsJsonAsync(A + "/vehicles/" + vehicle.Id, request)).StatusCode);
        var saved = (await fixture.OwnerA.GetFromJsonAsync<VehicleResponse>(A + "/vehicles/" + vehicle.Id))!;
        Assert.Equal(updated, saved);
        await using var db = fixture.OpenRuntimeContext(new TenantContext());
        await using var tx = await TenantTransaction.BeginAsync(db, fixture.UserA, default);
        var ctx = new TenantContext();
        await TenantTransaction.SelectTenantAsync(db, ctx, fixture.CompanyA.Id, fixture.UserA, default);
        // RLS is independent of the optional EF filter; inspect the tenant-scoped audit directly.
        var audits = await db.AuditEvents.IgnoreQueryFilters().Where(a => a.EntityId == vehicle.Id).ToArrayAsync();
        Assert.Equal(2, audits.Length); Assert.Contains(audits, a => a.Action == "vehicle.created"); Assert.Contains(audits, a => a.Action == "vehicle.updated");
    }

    [Fact]
    public async Task A_plate_is_unique_across_company_units_even_when_inactive_but_can_exist_in_another_company()
    {
        var vehicle = await Create("dup1234");
        var extra = (await (await fixture.OwnerA.PostAsJsonAsync(A + "/units", new CreateUnitRequest("Outra filial", "Rua dois, 2"))).Content.ReadFromJsonAsync<UnitResponse>())!;
        var request = new CreateVehicleRequest("Duplicado", "DUP-1234", "pickup", extra.Id);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(A + "/vehicles", request)).StatusCode);
        (await fixture.OwnerA.PutAsJsonAsync(A + "/vehicles/" + vehicle.Id, new UpdateVehicleRequest(vehicle.Name, vehicle.Plate, vehicle.Type, vehicle.UnitId, false, vehicle.Version))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(A + "/vehicles", request)).StatusCode);
        var other = await Create("dup1234", fixture.CompanyB.InitialUnitId, fixture.OwnerB, B);
        Assert.NotEqual(vehicle.Id, other.Id);
        var second = await Create("sec1a23");
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PutAsJsonAsync(A + "/vehicles/" + second.Id, new UpdateVehicleRequest(second.Name, "DUP1234", second.Type, second.UnitId, true, second.Version))).StatusCode);
    }

    [Fact]
    public async Task Access_is_scoped_to_company_units_and_readers_cannot_manage_vehicles()
    {
        var initial = await Create("esc1234");
        var extra = (await (await fixture.OwnerA.PostAsJsonAsync(A + "/units", new CreateUnitRequest("Filial restrita", "Rua 3, 3"))).Content.ReadFromJsonAsync<UnitResponse>())!;
        var hidden = await Create("esc1a23", extra.Id);
        var person = await fixture.NewUserAsync(); using var client = person.Client;
        var roles = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(A + "/roles"))!;
        var linked = (await (await fixture.OwnerA.PostAsJsonAsync(A + "/members", new AddMemberRequest(person.Id, roles.Single(r => r.Name == "Atendente").Id, false, [initial.UnitId]))).Content.ReadFromJsonAsync<MemberResponse>())!;
        var listed = (await client.GetFromJsonAsync<VehicleResponse[]>(A + "/vehicles"))!;
        Assert.Contains(listed, v => v.Id == initial.Id); Assert.DoesNotContain(listed, v => v.Id == hidden.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(A + "/vehicles/" + hidden.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(A + "/vehicles?unitId=" + extra.Id)).StatusCode);
        var request = new CreateVehicleRequest("Sem permissão", "neg1234", "other", initial.UnitId);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(A + "/vehicles", request)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(A + "/vehicles/" + initial.Id, new UpdateVehicleRequest(initial.Name, initial.Plate, initial.Type, initial.UnitId, false, initial.Version))).StatusCode);
        (await fixture.OwnerA.PutAsJsonAsync(A + "/members/" + linked.Id, new UpdateMemberRequest("Administrador local", roles.Single(r => r.Name == "Administrador").Id, false, [initial.UnitId], linked.Version))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(A + "/vehicles", request with { UnitId = extra.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync(A + "/vehicles/" + hidden.Id, new UpdateVehicleRequest(hidden.Name, hidden.Plate, hidden.Type, initial.UnitId, true, hidden.Version))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(A + "/vehicles", request)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.GetAsync(B + "/vehicles/" + initial.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.GetAsync(A + "/vehicles")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.Platform.GetAsync(A + "/vehicles")).StatusCode);
    }

    [Fact]
    public async Task Invalid_vehicle_data_or_foreign_unit_is_rejected_and_cookie_writes_require_csrf()
    {
        var request = new CreateVehicleRequest("Validação", "val1234", "motorcycle", fixture.CompanyA.InitialUnitId);
        foreach (var invalid in new[] { request with { Name = " " }, request with { Plate = "1234567" }, request with { Type = "invalid" }, request with { UnitId = fixture.CompanyB.InitialUnitId } })
            Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(A + "/vehicles", invalid)).StatusCode);
        using var anonymous = fixture.Anonymous();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(A + "/vehicles")).StatusCode);
        using var cookie = await fixture.LoginAsync("owner-a@test.invalid", cookies: true);
        Assert.Equal(HttpStatusCode.BadRequest, (await cookie.PostAsJsonAsync(A + "/vehicles", request)).StatusCode);
        var csrf = (await cookie.GetFromJsonAsync<AccessFixture.Csrf>("/api/v1/auth/csrf"))!;
        cookie.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf.Token);
        Assert.Equal(HttpStatusCode.Created, (await cookie.PostAsJsonAsync(A + "/vehicles", request)).StatusCode);
    }

    [Fact]
    public async Task Rls_composite_foreign_key_and_plate_constraint_protect_direct_database_access()
    {
        var vehicle = await Create("sql1234");
        await using var connection = new NpgsqlConnection(fixture.RuntimeConnection);
        await connection.OpenAsync();
        Assert.Equal(0L, await new NpgsqlCommand("SELECT count(*) FROM vehicles", connection).ExecuteScalarAsync());
        foreach (var scenario in new[] {
            (Tenant: fixture.CompanyA.Id, Unit: fixture.CompanyB.InitialUnitId, Plate: "SQL1A23", Expected: PostgresErrorCodes.ForeignKeyViolation),
            (Tenant: fixture.CompanyB.Id, Unit: fixture.CompanyB.InitialUnitId, Plate: "SQL1B23", Expected: PostgresErrorCodes.InsufficientPrivilege),
            (Tenant: fixture.CompanyA.Id, Unit: fixture.CompanyA.InitialUnitId, Plate: "INVALID", Expected: PostgresErrorCodes.CheckViolation),
            (Tenant: fixture.CompanyA.Id, Unit: fixture.CompanyA.InitialUnitId, Plate: "SQL1234", Expected: PostgresErrorCodes.UniqueViolation),
        })
        {
            await using var tx = await connection.BeginTransactionAsync();
            var context = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenant, true)", connection);
            context.Parameters.AddWithValue("tenant", fixture.CompanyA.Id.ToString()); await context.ExecuteNonQueryAsync();
            var insert = new NpgsqlCommand("INSERT INTO vehicles (id,tenant_id,unit_id,name,plate,type,is_active,version,created_at) VALUES (@id,@tenant,@unit,'Tentativa',@plate,'motorcycle',true,1,now())", connection);
            insert.Parameters.AddWithValue("id", Guid.NewGuid()); insert.Parameters.AddWithValue("tenant", scenario.Tenant);
            insert.Parameters.AddWithValue("unit", scenario.Unit); insert.Parameters.AddWithValue("plate", scenario.Plate);
            Assert.Equal(scenario.Expected, (await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync())).SqlState);
            await tx.RollbackAsync();
        }
        Assert.Equal(0L, await new NpgsqlCommand("SELECT count(*) FROM vehicles", connection).ExecuteScalarAsync());
    }
}
