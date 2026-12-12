using System.Net;
using System.Net.Http.Json;
using Npgsql;
using OnEntrega.Contracts.V1;

namespace OnEntrega.IntegrationTests;

public sealed class CargoTests : IAsyncLifetime
{
    private readonly AccessFixture fixture = new() { PoolSize = 8 };
    private string Root => $"/api/v1/tenants/{fixture.CompanyA.Id}";
    private Guid Unit => fixture.CompanyA.InitialUnitId;
    public Task InitializeAsync() => fixture.InitializeAsync();
    public Task DisposeAsync() => fixture.DisposeAsync();
    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
    private async Task<(ShiftResponse Shift, ProductResponse Product)> Setup()
    {
        var product = await Read<ProductResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/products", new CreateProductRequest("AGUA20", "AGUA 20L", 12m, null, null)));
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/inventory/movements", new CreateStockMovementRequest(Guid.NewGuid(), Unit, product.Id, "entry", 20, 8, "Estoque inicial", 0))).EnsureSuccessStatusCode();
        var vehicle = await Read<VehicleResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/vehicles", new CreateVehicleRequest("CAMINHONETE", "CAR1A23", "pickup", Unit)));
        var shift = await Read<ShiftResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/shifts", new OpenShiftRequest(Guid.NewGuid(), Unit, vehicle.Id)));
        return (shift, product);
    }
    private string Path(Guid shiftId) => Root + $"/shifts/{shiftId}/cargo";
    private TransferCargoRequest Load(Guid product, int full = 10, int empty = 2) => new(Guid.NewGuid(), product, "load", full, empty, "Carga inicial", 0, 1);
    private async Task<CargoResponse> Cargo(Guid shiftId) => (await fixture.OwnerA.GetFromJsonAsync<CargoResponse>(Path(shiftId)))!;
    private async Task<StockBalanceResponse> Stock(Guid product) => (await fixture.OwnerA.GetFromJsonAsync<StockBalanceResponse>(Root + $"/inventory/balances/{product}?unitId={Unit}"))!;
    private async Task<ShiftResponse> Current() => Assert.Single((await fixture.OwnerA.GetFromJsonAsync<ShiftResponse[]>(Root + "/shifts?unitId=" + Unit))!);

    [Fact]
    public async Task Load_replenishment_and_return_conserve_stock_and_keep_an_immutable_auditable_history()
    {
        var (shift, product) = await Setup();
        var first = Load(product.Id);
        (await fixture.OwnerA.PostAsJsonAsync(Path(shift.Id), first)).EnsureSuccessStatusCode();
        (await fixture.OwnerA.PostAsJsonAsync(Path(shift.Id), first with { OperationId = Guid.NewGuid(), FullQuantity = 3, EmptyQuantity = 0, ExpectedCargoVersion = 1, ExpectedStockVersion = 2 })).EnsureSuccessStatusCode();
        var cargo = await Cargo(shift.Id); var balance = Assert.Single(cargo.Balances); var stock = await Stock(product.Id);
        Assert.Equal(13, balance.FullQuantity); Assert.Equal(2, balance.EmptyQuantity);
        Assert.Equal(7, stock.FullQuantity); Assert.Equal(6, stock.EmptyQuantity);
        var returned = first with { OperationId = Guid.NewGuid(), Kind = "return", FullQuantity = 13, EmptyQuantity = 2, ExpectedCargoVersion = 2, ExpectedStockVersion = 3, Reason = "Retorno à base" };
        (await fixture.OwnerA.PostAsJsonAsync(Path(shift.Id), returned)).EnsureSuccessStatusCode();
        cargo = await Cargo(shift.Id); balance = Assert.Single(cargo.Balances); stock = await Stock(product.Id);
        Assert.Equal(0, balance.FullQuantity); Assert.Equal(0, balance.EmptyQuantity);
        Assert.Equal(20, stock.FullQuantity); Assert.Equal(8, stock.EmptyQuantity); Assert.Equal(3, cargo.Total);
        Assert.Equal("RETORNO À BASE", cargo.Movements[0].Reason);
        Assert.All(cargo.Movements, m => Assert.False(string.IsNullOrWhiteSpace(m.ActorName)));
        var history = (await fixture.OwnerA.GetFromJsonAsync<StockMovementPage>(Root + $"/inventory/movements?unitId={Unit}"))!;
        foreach (var m in cargo.Movements) {
            var other = Assert.Single(history.Items, s => s.Id == m.Id);
            Assert.Equal(-m.FullDelta, other.FullDelta); Assert.Equal(-m.EmptyDelta, other.EmptyDelta);
        }
        await using var connection = new NpgsqlConnection(fixture.RuntimeConnection); await connection.OpenAsync();
        await using var tx = await connection.BeginTransactionAsync();
        await using var select = new NpgsqlCommand("SELECT set_config('app.tenant_id', @t, true)", connection, tx);
        select.Parameters.AddWithValue("t", fixture.CompanyA.Id.ToString()); await select.ExecuteNonQueryAsync();
        // Runtime has no UPDATE policy for history, so PostgreSQL hides every mutable row.
        Assert.Equal(0, await new NpgsqlCommand("UPDATE shift_cargo_movements SET reason = 'INVALIDO'", connection, tx).ExecuteNonQueryAsync());
        Assert.Equal(0L, await new NpgsqlCommand("SELECT count(*) FROM shift_cargo_movements WHERE reason = 'INVALIDO'", connection, tx).ExecuteScalarAsync());
    }

    [Fact]
    public async Task Concurrent_retries_and_distinct_loads_never_duplicate_or_oversell_and_replay_survives_closing()
    {
        var (shift, product) = await Setup(); var request = Load(product.Id);
        var replies = await Task.WhenAll(fixture.OwnerA.PostAsJsonAsync(Path(shift.Id), request), fixture.OwnerA.PostAsJsonAsync(Path(shift.Id), request));
        Assert.All(replies, r => Assert.True(r.IsSuccessStatusCode));
        Assert.Equal(1, (await Cargo(shift.Id)).Total); Assert.Equal(10, (await Stock(product.Id)).FullQuantity);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(Path(shift.Id), request with { FullQuantity = 1 })).StatusCode);
        var next = request with { OperationId = Guid.NewGuid(), ExpectedCargoVersion = 1, ExpectedStockVersion = 2, FullQuantity = 8, EmptyQuantity = 0 };
        replies = await Task.WhenAll(fixture.OwnerA.PostAsJsonAsync(Path(shift.Id), next), fixture.OwnerA.PostAsJsonAsync(Path(shift.Id), next with { OperationId = Guid.NewGuid() }));
        Assert.Single(replies, r => r.IsSuccessStatusCode); Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(18, Assert.Single((await Cargo(shift.Id)).Balances).FullQuantity); Assert.Equal(2, (await Stock(product.Id)).FullQuantity);
        var current = await Current();
        var closing = await Read<ShiftResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/close-requests", new RequestShiftCloseRequest(current.Version)));
        var returned = request with { OperationId = Guid.NewGuid(), Kind = "return", FullQuantity = 18, ExpectedCargoVersion = 2, ExpectedStockVersion = 3 };
        (await fixture.OwnerA.PostAsJsonAsync(Path(shift.Id), returned)).EnsureSuccessStatusCode();
        current = await Current();
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/confirm-close", new ConfirmShiftCloseRequest(current.Version, true, null))).EnsureSuccessStatusCode();
        (await fixture.OwnerA.PostAsJsonAsync(Path(shift.Id), returned)).EnsureSuccessStatusCode();
        Assert.Equal(3, (await Cargo(shift.Id)).Total);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(Path(shift.Id), returned with { OperationId = Guid.NewGuid() })).StatusCode);
    }

    [Fact]
    public async Task Insufficient_invalid_and_stale_transfers_roll_back_both_sides_and_closing_requires_zero_cargo()
    {
        var (shift, product) = await Setup(); var request = Load(product.Id);
        foreach (var invalid in new[] { request with { FullQuantity = -1 }, request with { FullQuantity = 0, EmptyQuantity = 0 }, request with { Kind = "count" }, request with { Reason = " " }, request with { ExpectedStockVersion = -1 } })
            Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(Path(shift.Id), invalid)).StatusCode);
        foreach (var invalid in new[] { request with { FullQuantity = 21 }, request with { Kind = "return" }, request with { ExpectedStockVersion = 0 } })
            Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(Path(shift.Id), invalid)).StatusCode);
        Assert.Empty((await Cargo(shift.Id)).Balances); Assert.Equal(20, (await Stock(product.Id)).FullQuantity);
        (await fixture.OwnerA.PostAsJsonAsync(Path(shift.Id), request)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/close-requests", new RequestShiftCloseRequest(shift.Version))).StatusCode);
        var current = await Current();
        var closing = await Read<ShiftResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/close-requests", new RequestShiftCloseRequest(current.Version)));
        var refusal = await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/confirm-close", new ConfirmShiftCloseRequest(closing.Version, true, null));
        Assert.Equal(HttpStatusCode.Conflict, refusal.StatusCode); Assert.Contains("shift_cargo_pending", await refusal.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(Path(shift.Id), request with { OperationId = Guid.NewGuid(), ExpectedCargoVersion = 1, ExpectedStockVersion = 2 })).StatusCode);
        (await fixture.OwnerA.PostAsJsonAsync(Path(shift.Id), request with { OperationId = Guid.NewGuid(), Kind = "return", ExpectedCargoVersion = 1, ExpectedStockVersion = 2 })).EnsureSuccessStatusCode();
        current = await Current();
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/confirm-close", new ConfirmShiftCloseRequest(closing.Version, true, null))).StatusCode);
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/confirm-close", new ConfirmShiftCloseRequest(current.Version, true, null))).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Company_branch_and_driver_scope_are_enforced_and_database_rls_hides_cargo()
    {
        var (shift, product) = await Setup(); var request = Load(product.Id);
        (await fixture.OwnerA.PostAsJsonAsync(Path(shift.Id), request)).EnsureSuccessStatusCode();
        var foreign = $"/api/v1/tenants/{fixture.CompanyB.Id}/shifts/{shift.Id}/cargo";
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.GetAsync(foreign)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.PostAsJsonAsync(foreign, request)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.GetAsync(Path(shift.Id))).StatusCode);
        var person = await fixture.NewUserAsync(); using var driver = person.Client;
        var role = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!.Single(r => r.Name == "Entregador");
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(person.Id, role.Id, false, [Unit]))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await driver.GetAsync(Path(shift.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await driver.PostAsJsonAsync(Path(shift.Id), request)).StatusCode);
        var vehicle = await Read<VehicleResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/vehicles", new CreateVehicleRequest("MOTO", "CAR2A23", "motorcycle", Unit)));
        var own = await Read<ShiftResponse>(await driver.PostAsJsonAsync(Root + "/shifts", new OpenShiftRequest(Guid.NewGuid(), Unit, vehicle.Id)));
        var ownCargo = request with { OperationId = Guid.NewGuid(), FullQuantity = 1, EmptyQuantity = 0, ExpectedStockVersion = 2 };
        (await fixture.OwnerA.PostAsJsonAsync(Path(own.Id), ownCargo)).EnsureSuccessStatusCode();
        Assert.Equal(1, Assert.Single((await driver.GetFromJsonAsync<CargoResponse>(Path(own.Id)))!.Balances).FullQuantity);
        var other = await Read<UnitResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("OUTRA", "RUA OUTRA")));
        var attendant = await fixture.NewUserAsync(); using var limited = attendant.Client;
        var attendantRole = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!.Single(r => r.Name == "Atendente");
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(attendant.Id, attendantRole.Id, false, [other.Id]))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await limited.GetAsync(Path(shift.Id))).StatusCode);
        await using var connection = new NpgsqlConnection(fixture.RuntimeConnection); await connection.OpenAsync();
        foreach (var table in new[] { "shift_cargo_balances", "shift_cargo_movements" })
            Assert.Equal(0L, await new NpgsqlCommand($"SELECT count(*) FROM {table}", connection).ExecuteScalarAsync());
        await using var tx = await connection.BeginTransactionAsync();
        await using var select = new NpgsqlCommand("SELECT set_config('app.tenant_id', @t, true)", connection, tx);
        select.Parameters.AddWithValue("t", fixture.CompanyB.Id.ToString()); await select.ExecuteNonQueryAsync();
        foreach (var table in new[] { "shift_cargo_balances", "shift_cargo_movements" })
            Assert.Equal(0L, await new NpgsqlCommand($"SELECT count(*) FROM {table}", connection, tx).ExecuteScalarAsync());
    }

    [Fact]
    public async Task Inactive_products_allow_return_and_composite_fk_rejects_moving_cargo_to_another_branch()
    {
        var (shift, product) = await Setup(); var request = Load(product.Id);
        (await fixture.OwnerA.PostAsJsonAsync(Path(shift.Id), request)).EnsureSuccessStatusCode();
        (await fixture.OwnerA.PutAsJsonAsync(Root + "/products/" + product.Id, new UpdateProductRequest(product.Code, product.Name, product.ExchangePrice, null, null, false, product.Version))).EnsureSuccessStatusCode();
        var next = request with { OperationId = Guid.NewGuid(), ExpectedCargoVersion = 1, ExpectedStockVersion = 2 };
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(Path(shift.Id), next)).StatusCode);
        (await fixture.OwnerA.PostAsJsonAsync(Path(shift.Id), next with { Kind = "return" })).EnsureSuccessStatusCode();
        var other = await Read<UnitResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("OUTRA", "RUA OUTRA")));
        await using var connection = new NpgsqlConnection(fixture.RuntimeConnection); await connection.OpenAsync();
        await using var tx = await connection.BeginTransactionAsync();
        await using var select = new NpgsqlCommand("SELECT set_config('app.tenant_id', @t, true)", connection, tx);
        select.Parameters.AddWithValue("t", fixture.CompanyA.Id.ToString()); await select.ExecuteNonQueryAsync();
        await using var invalid = new NpgsqlCommand("UPDATE shift_cargo_balances SET unit_id = @u", connection, tx);
        invalid.Parameters.AddWithValue("u", other.Id);
        var ex = await Assert.ThrowsAsync<PostgresException>(() => invalid.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, ex.SqlState);
    }
}
