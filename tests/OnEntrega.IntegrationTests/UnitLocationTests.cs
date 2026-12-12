using System.Net;
using System.Net.Http.Json;
using OnEntrega.Contracts.V1;

namespace OnEntrega.IntegrationTests;

public sealed class UnitLocationTests(AccessFixture fixture) : IClassFixture<AccessFixture>
{
    private string Root => $"/api/v1/tenants/{fixture.CompanyA.Id}";
    private static readonly AddressDetails Address = new("82030240", "RUA TESTE", "100", "CENTRO", "CURITIBA", "PR");
    private static UnitLocationRequest Point => new(-25.4, -49.3, "manual", Address);
    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    [Fact]
    public async Task Location_is_saved_exposed_to_authorised_maps_and_invalidated_only_by_address_changes()
    {
        var unit = await Read<UnitResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("BASE LOCALIZADA", "RUA TESTE, 100", Address, Point)));
        Assert.Equal(-25.4, unit.Location!.Latitude);
        Assert.Equal(Address, unit.Location.ConfirmedAddress);
        // Compare the stored timestamp after PostgreSQL's microsecond precision conversion.
        unit = await Read<UnitResponse>(await fixture.OwnerA.GetAsync(Root + $"/units/{unit.Id}"));
        var map = await Read<OperationMapResponse>(await fixture.OwnerA.GetAsync(Root + $"/operation-map?unitId={unit.Id}"));
        Assert.Equal(new MapPoint(-25.4, -49.3), map.Units.Single(u => u.Id == unit.Id).Location);
        var vehicle = await Read<VehicleResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/vehicles", new CreateVehicleRequest("MOTO BASE", "BAS1A23", "motorcycle", unit.Id)));
        var shift = await Read<ShiftResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/shifts", new OpenShiftRequest(Guid.NewGuid(), unit.Id, vehicle.Id)));
        Assert.Equal(map.Units.Single(u => u.Id == unit.Id).Location, shift.UnitLocation);
        var rename = new UpdateUnitRequest("BASE RENOMEADA", unit.Address, unit.Version, Address);
        var preserved = await Read<UnitResponse>(await fixture.OwnerA.PutAsJsonAsync(Root + $"/units/{unit.Id}", rename));
        Assert.Equal(unit.Location, preserved.Location);
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PutAsJsonAsync(Root + $"/units/{unit.Id}", rename)).StatusCode);
        var changedAddress = Address with { Number = "200" };
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PutAsJsonAsync(Root + $"/units/{unit.Id}",
            rename with { ExpectedVersion = preserved.Version, AddressDetails = changedAddress, Location = Point })).StatusCode);
        var changed = await Read<UnitResponse>(await fixture.OwnerA.PutAsJsonAsync(Root + $"/units/{unit.Id}",
            rename with { ExpectedVersion = preserved.Version, AddressDetails = changedAddress }));
        Assert.Null(changed.Location);
        var mine = await Read<ShiftResponse>(await fixture.OwnerA.GetAsync(Root + "/shifts/mine"));
        Assert.Null(mine.UnitLocation);
        var located = await Read<UnitResponse>(await fixture.OwnerA.PutAsJsonAsync(Root + $"/units/{unit.Id}",
            rename with { ExpectedVersion = changed.Version, AddressDetails = changedAddress, Location = Point with { ConfirmedAddress = changedAddress } }));
        Assert.NotNull(located.Location);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.GetAsync(Root + $"/units/{unit.Id}")).StatusCode);
        var other = await Read<OperationMapResponse>(await fixture.OwnerB.GetAsync($"/api/v1/tenants/{fixture.CompanyB.Id}/operation-map"));
        Assert.DoesNotContain(other.Units, u => u.Id == unit.Id);
        var person = await fixture.NewUserAsync(); using var restricted = person.Client;
        var roles = await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles");
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(person.Id, roles!.Single(r => r.Name == "Administrador").Id, false, [fixture.CompanyA.InitialUnitId]))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await restricted.GetAsync(Root + $"/units/{unit.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await restricted.GetAsync(Root + $"/operation-map?unitId={unit.Id}")).StatusCode);
    }

    [Fact]
    public async Task Invalid_or_stale_coordinate_payloads_are_rejected_and_search_uses_a_complete_address()
    {
        foreach (var point in new[] { Point with { Latitude = 91 }, Point with { Longitude = -181 }, Point with { Provider = "unknown" }, Point with { ConfirmedAddress = null }, Point with { ConfirmedAddress = Address with { Number = "999" } } })
            Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("BASE INVALIDA", "RUA TESTE, 100", Address, point))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PostAsJsonAsync(Root + "/units/address-location/search", Address with { PostalCode = "1" })).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await fixture.OwnerA.PostAsJsonAsync(Root + "/units/address-location/search", Address)).StatusCode);
    }
}
