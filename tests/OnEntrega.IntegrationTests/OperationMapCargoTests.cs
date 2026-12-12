using System.Net;
using System.Net.Http.Json;
using Npgsql;
using OnEntrega.Contracts.V1;

namespace OnEntrega.IntegrationTests;

public sealed partial class OrderAssignmentTests
{
    [Fact]
    public async Task Map_cargo_shows_physical_full_and_empty_quantities_with_capped_reservations_scoped_to_each_shift_and_unit()
    {
        var (shift, driver, _) = await Driver(); using var cleanup = driver;
        var (emptyShift, emptyDriver, _) = await Driver(plate: "CGO2A23"); using var emptyCleanup = emptyDriver;
        var (product, details) = await Catalog(); await Load(shift.Id, product.Id);
        var emptyProduct = await Read<ProductResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/products", new CreateProductRequest("EMPTY20", "RECIPIENTE 20L", 12m, 40m, 28m)));
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/inventory/movements", new CreateStockMovementRequest(Guid.NewGuid(), Unit, emptyProduct.Id, "entry", 0, 4, "INICIAL", 0))).EnsureSuccessStatusCode();
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/cargo", new TransferCargoRequest(Guid.NewGuid(), emptyProduct.Id, "load", 0, 2, "VAZIOS", 0, 1))).EnsureSuccessStatusCode();
        var order = await Create(details with { Items = [new(product.Id, "exchange", 12, 0, product.Version), new(emptyProduct.Id, "empty_container", 1, 0, emptyProduct.Version)] });
        (await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/assign", new AssignOrderRequest(Guid.NewGuid(), shift.Id, order.Version))).EnsureSuccessStatusCode();
        var map = (await fixture.OwnerA.GetFromJsonAsync<OperationMapResponse>(Root + "/operation-map"))!;
        var cargo = map.Drivers.Single(d => d.ShiftId == shift.Id).Cargo!;
        Assert.Equal(2, cargo.Length);
        var full = cargo.Single(c => c.ProductId == product.Id);
        Assert.Equal(product.Name, full.ProductName); Assert.Equal(10, full.FullQuantity); Assert.Equal(5, full.EmptyQuantity);
        Assert.Equal(10, full.ReservedFull); Assert.Equal(0, full.ReservedEmpty); // Demand is 12, physical possession stays 10.
        var empties = cargo.Single(c => c.ProductId == emptyProduct.Id);
        Assert.Equal(0, empties.FullQuantity); Assert.Equal(2, empties.EmptyQuantity); Assert.Equal(1, empties.ReservedEmpty);
        Assert.Empty(map.Drivers.Single(d => d.ShiftId == emptyShift.Id).Cargo!);
        foreach (var item in (await Cargo(shift.Id)).Balances)
        {
            var row = cargo.Single(c => c.ProductId == item.ProductId);
            Assert.Equal(item.FullQuantity, row.FullQuantity); Assert.Equal(item.EmptyQuantity, row.EmptyQuantity);
            Assert.Equal(item.ReservedFull, row.ReservedFull); Assert.Equal(item.ReservedEmpty, row.ReservedEmpty);
        }
        // A balance reduced to zero is omitted instead of being shown as cargo still in possession.
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/cargo", new TransferCargoRequest(Guid.NewGuid(), emptyProduct.Id, "return", 0, 1, "RETORNO", 1, 2))).EnsureSuccessStatusCode();
        await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/unassign", new UnassignOrderRequest(Guid.NewGuid(), 2, "REPROGRAMAR")));
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/cargo", new TransferCargoRequest(Guid.NewGuid(), emptyProduct.Id, "return", 0, 1, "RETORNO FINAL", 2, 3))).EnsureSuccessStatusCode();
        map = (await fixture.OwnerA.GetFromJsonAsync<OperationMapResponse>(Root + "/operation-map"))!;
        Assert.Single(map.Drivers.Single(d => d.ShiftId == shift.Id).Cargo!);

        var otherUnit = await Read<UnitResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("OUTRA BASE", "OUTRA RUA")));
        var (otherShift, otherDriver, _) = await Driver(otherUnit.Id, "CGO3A23"); using var otherCleanup = otherDriver;
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/inventory/movements", new CreateStockMovementRequest(Guid.NewGuid(), otherUnit.Id, product.Id, "entry", 2, 0, "OUTRA BASE", 0))).EnsureSuccessStatusCode();
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{otherShift.Id}/cargo", new TransferCargoRequest(Guid.NewGuid(), product.Id, "load", 2, 0, "OUTRA CARGA", 0, 1))).EnsureSuccessStatusCode();
        var onlyOther = (await fixture.OwnerA.GetFromJsonAsync<OperationMapResponse>(Root + "/operation-map?unitId=" + otherUnit.Id))!;
        Assert.Equal(otherShift.Id, Assert.Single(onlyOther.Drivers).ShiftId); Assert.Equal(2, Assert.Single(onlyOther.Drivers[0].Cargo!).FullQuantity);
        Assert.DoesNotContain((await fixture.OwnerA.GetFromJsonAsync<OperationMapResponse>(Root + "/operation-map?unitId=" + Unit))!.Drivers, d => d.ShiftId == otherShift.Id);
        var person = await fixture.NewUserAsync(); using var restricted = person.Client;
        var admin = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!.Single(r => r.Name == "Administrador");
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(person.Id, admin.Id, false, [otherUnit.Id]))).EnsureSuccessStatusCode();
        Assert.Equal(otherShift.Id, Assert.Single((await restricted.GetFromJsonAsync<OperationMapResponse>(Root + "/operation-map"))!.Drivers).ShiftId);
        Assert.Equal(HttpStatusCode.NotFound, (await restricted.GetAsync(Root + "/operation-map?unitId=" + Unit)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.GetAsync(Root + "/operation-map")).StatusCode);
        Assert.Empty((await fixture.OwnerB.GetFromJsonAsync<OperationMapResponse>($"/api/v1/tenants/{fixture.CompanyB.Id}/operation-map"))!.Drivers);
    }

    [Fact]
    public async Task Map_cargo_is_not_exposed_without_shift_read_permission()
    {
        var (shift, driver, _) = await Driver(); using var cleanup = driver;
        var (product, details) = await Catalog(); await Load(shift.Id, product.Id); await Create(details);
        var admin = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!.Single(r => r.Name == "Administrador");
        await using (var connection = new NpgsqlConnection(fixture.RuntimeConnection))
        {
            await connection.OpenAsync(); await using var tx = await connection.BeginTransactionAsync();
            await using var command = new NpgsqlCommand("SELECT set_config('app.tenant_id', @t, true); DELETE FROM role_permissions WHERE role_id = @r AND permission = 'shifts.read'", connection, tx);
            command.Parameters.AddWithValue("t", fixture.CompanyA.Id.ToString()); command.Parameters.AddWithValue("r", admin.Id);
            await command.ExecuteNonQueryAsync(); await tx.CommitAsync();
        }
        var map = (await fixture.OwnerA.GetFromJsonAsync<OperationMapResponse>(Root + "/operation-map"))!;
        Assert.False(map.CanReadDrivers); Assert.Empty(map.Drivers); Assert.Single(map.Orders);
    }
}
