using System.Net;
using System.Net.Http.Json;
using Npgsql;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using OnEntrega.Infrastructure.Authentication;
using OnEntrega.Contracts.V1;

namespace OnEntrega.IntegrationTests;

public sealed partial class OrderAssignmentTests
{
    [Fact]
    public async Task Deactivated_identity_is_not_recommended_and_cannot_receive_new_assignments()
    {
        var (shift, driver, member) = await Driver(); using var cleanup = driver;
        var (_, details) = await Catalog(); var order = await Create(details);
        using var scope = fixture.Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var identity = (await users.FindByIdAsync(member.UserId.ToString()))!;
        identity.IsActive = false; Assert.True((await users.UpdateAsync(identity)).Succeeded);
        Assert.Empty((await fixture.OwnerA.GetFromJsonAsync<AssignmentOptionResponse[]>(OrderPath(order) + "/assignment-options"))!);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/assign", new AssignOrderRequest(Guid.NewGuid(), shift.Id, order.Version))).StatusCode);
    }

    [Fact]
    public async Task Assignment_options_include_scoped_gps_vehicle_and_active_trips_and_subtract_reserved_cargo()
    {
        var (shift, driver, _) = await Driver(); using var cleanup = driver;
        var (product, details) = await Catalog(); await Load(shift.Id, product.Id);
        var prior = await Create(details);
        (await fixture.OwnerA.PostAsJsonAsync(OrderPath(prior) + "/assign", new AssignOrderRequest(Guid.NewGuid(), shift.Id, prior.Version))).EnsureSuccessStatusCode();
        var order = await Create(details);
        var captured = DateTimeOffset.UtcNow;
        (await driver.PutAsJsonAsync(Root + $"/shifts/{shift.Id}/position", new ReportPositionRequest(-25.4, -49.2, 7, captured, true))).EnsureSuccessStatusCode();
        var option = Assert.Single((await fixture.OwnerA.GetFromJsonAsync<AssignmentOptionResponse[]>(OrderPath(order) + "/assignment-options"))!);
        Assert.True(option.CanReadLocation); Assert.Equal(-25.4, option.Location!.Latitude); Assert.Equal(7, option.Location.Accuracy);
        Assert.True(option.Location.IsMocked); Assert.InRange(Math.Abs((option.Location.CapturedAt - captured).TotalMilliseconds), 0, 1);
        Assert.Equal("motorcycle", option.VehicleType); Assert.Equal(1, option.ActiveTrips);
        Assert.Equal(8, Assert.Single(option.Cargo).AvailableFull);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.GetAsync(OrderPath(order) + "/assignment-options")).StatusCode);
        var otherUnit = await Read<UnitResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("OUTRA", "RUA OUTRA")));
        var (otherShift, otherDriver, _) = await Driver(otherUnit.Id, "OPT2A23"); using var otherCleanup = otherDriver;
        Assert.DoesNotContain((await fixture.OwnerA.GetFromJsonAsync<AssignmentOptionResponse[]>(OrderPath(order) + "/assignment-options"))!, o => o.ShiftId == otherShift.Id);

        // Retain order-management permission while removing only location access from this tenant's admin role.
        var role = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!.Single(r => r.Name == "Administrador");
        await using (var connection = new NpgsqlConnection(fixture.RuntimeConnection))
        {
            await connection.OpenAsync(); await using var tx = await connection.BeginTransactionAsync();
            await using var command = new NpgsqlCommand("SELECT set_config('app.tenant_id', @t, true); DELETE FROM role_permissions WHERE role_id = @r AND permission = 'shifts.read'", connection, tx);
            command.Parameters.AddWithValue("t", fixture.CompanyA.Id.ToString()); command.Parameters.AddWithValue("r", role.Id);
            await command.ExecuteNonQueryAsync(); await tx.CommitAsync();
        }
        option = Assert.Single((await fixture.OwnerA.GetFromJsonAsync<AssignmentOptionResponse[]>(OrderPath(order) + "/assignment-options"))!);
        Assert.False(option.CanReadLocation); Assert.Null(option.Location); Assert.Equal(8, option.Cargo[0].AvailableFull);
    }

    [Fact]
    public async Task Map_unassigned_quantity_tracks_partial_assignment_and_withdrawal_without_counting_previous_trips_twice()
    {
        var (shift, driver, _) = await Driver(); using var cleanup = driver;
        var (_, details) = await Catalog(); var order = await Create(details with { Items = [details.Items[0] with { Quantity = 5 }] });
        async Task<long> Remaining() => Assert.Single((await fixture.OwnerA.GetFromJsonAsync<OperationMapResponse>(Root + "/operation-map"))!.Orders).UnassignedQuantity;
        Assert.Equal(5, await Remaining());
        order = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/assign", new AssignOrderRequest(Guid.NewGuid(), shift.Id, order.Version, [new(order.Items[0].Id, 2)])));
        Assert.Equal(3, await Remaining());
        order = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/assign", new AssignOrderRequest(Guid.NewGuid(), shift.Id, order.Version)));
        Assert.Equal(0, await Remaining());
        await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/unassign", new UnassignOrderRequest(Guid.NewGuid(), order.Version, "REPROGRAMAR", order.Dispatches![1].Id)));
        Assert.Equal(3, await Remaining());
    }
}
