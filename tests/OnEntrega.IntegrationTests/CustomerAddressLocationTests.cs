using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using OnEntrega.Application.Maps;
using OnEntrega.Contracts.V1;

namespace OnEntrega.IntegrationTests;

public sealed class CustomerAddressLocationTests(AccessFixture fixture) : IClassFixture<AccessFixture>
{
    private string Root => $"/api/v1/tenants/{fixture.CompanyA.Id}";
    private static readonly AddressDetails Home = new("01001000", "Praça da Sé", "10", "Sé", "São Paulo", "sp");
    private static CustomerAddressRequest Address(double? latitude = -23.55, double longitude = -46.63, AddressDetails? details = null) =>
        new(null, "CASA", details ?? Home, true, Location: latitude.HasValue ? new(latitude.Value, longitude, "geoapify", details ?? Home) : null);
    private static CustomerAddressRequest Request(CustomerAddressResponse a) => new(a.Id, a.Label, a.AddressDetails, a.IsPrimary, a.Complement, a.Reference,
        a.Location is { } l ? new(l.Latitude, l.Longitude, l.Provider, l.ConfirmedAddress) : null);
    private static UpdateCustomerRequest Edit(CustomerResponse c) => new(c.Name, c.PhoneNumber, c.Addresses.Select(Request).ToArray(), c.IsActive, c.Version);
    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
    private async Task<CustomerResponse> Create(CustomerAddressRequest[]? addresses = null, HttpClient? client = null) =>
        await Read<CustomerResponse>(await (client ?? fixture.OwnerA).PostAsJsonAsync(Root + "/customers", new CreateCustomerRequest("CLIENTE LOCALIZADO", "41999997777", addresses ?? [Address()])));
    private async Task<OrderResponse> Order(CustomerResponse customer, Guid? addressId = null, HttpClient? client = null)
    {
        client ??= fixture.OwnerA;
        var p = await Read<ProductResponse>(await client.PostAsJsonAsync(Root + "/products", new CreateProductRequest(Guid.NewGuid().ToString("N")[..12], "AGUA", 12m, null, null)));
        return await Read<OrderResponse>(await client.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(),
            new(fixture.CompanyA.InitialUnitId, customer.Id, addressId ?? customer.Addresses[0].Id, "whatsapp", "on_delivery", "pix", [new(p.Id, "exchange", 1, 0, p.Version)]))));
    }

    [Fact]
    public async Task Each_address_has_its_own_point_and_new_orders_copy_the_selected_address()
    {
        var c = await Create([Address(), Address(-23.56, -46.64, Home with { Number = "20" }) with { Label = "TRABALHO", IsPrimary = false }]);
        Assert.All(c.Addresses, a => { Assert.NotNull(a.Location); Assert.Equal(a.AddressDetails, a.Location!.ConfirmedAddress); Assert.Equal("SP", a.AddressDetails.State); });
        var home = c.Addresses.Single(a => a.IsPrimary); var work = c.Addresses.Single(a => !a.IsPrimary);
        var first = await Order(c, home.Id); var second = await Order(c, work.Id);
        Assert.Equal(-23.55, first.Destination!.Latitude); Assert.Equal(-23.56, second.Destination!.Latitude);
        Assert.Equal(home.Location!.ConfirmedAt, first.Destination.ConfirmedAt); Assert.Equal("geoapify", first.Destination.Provider);
        Assert.Equal(1, first.Destination.Version); Assert.Equal("20", second.Address.AddressDetails.Number);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.GetAsync(Root + "/customers/" + c.Id)).StatusCode);
        var foreign = await Read<CustomerResponse>(await fixture.OwnerB.PostAsJsonAsync($"/api/v1/tenants/{fixture.CompanyB.Id}/customers",
            new CreateCustomerRequest("OUTRA EMPRESA", "41999997778", [Address(-20, -40)])));
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.PutAsJsonAsync(Root + "/customers/" + c.Id, Edit(c) with { Addresses = foreign.Addresses.Select(Request).ToArray() })).StatusCode);
    }

    [Fact]
    public async Task Edits_preserve_old_orders_invalidate_changed_addresses_and_detect_stale_versions()
    {
        var c = await Create(); var first = await Order(c); var a = Request(c.Addresses[0]);
        var changed = await Read<CustomerResponse>(await fixture.OwnerA.PutAsJsonAsync(Root + "/customers/" + c.Id, Edit(c) with {
            Addresses = [a with { Location = a.Location! with { Latitude = -23.57, Provider = "manual" } }] }));
        Assert.Equal(HttpStatusCode.Conflict, (await fixture.OwnerA.PutAsJsonAsync(Root + "/customers/" + c.Id, Edit(c))).StatusCode);
        Assert.Equal(-23.57, (await Order(changed)).Destination!.Latitude);
        var old = await fixture.OwnerA.GetFromJsonAsync<OrderResponse>(Root + "/orders/" + first.Id);
        Assert.Equal(-23.55, old!.Destination!.Latitude); Assert.Equal(first.Version, old.Version);
        // Older clients omit the new field: complementary information does not discard the building point.
        var complement = await Read<CustomerResponse>(await fixture.OwnerA.PutAsJsonAsync(Root + "/customers/" + c.Id, Edit(changed) with {
            Addresses = [Request(changed.Addresses[0]) with { Location = null, Complement = "APTO 2", Reference = "PORTÃO" }] }));
        Assert.Equal(changed.Addresses[0].Location, complement.Addresses[0].Location);
        var nextAddress = complement.Addresses[0].AddressDetails with { Number = "99" };
        var pending = await Read<CustomerResponse>(await fixture.OwnerA.PutAsJsonAsync(Root + "/customers/" + c.Id, Edit(complement) with {
            Addresses = [Request(complement.Addresses[0]) with { AddressDetails = nextAddress, Location = null }] }));
        Assert.Null(pending.Addresses[0].Location); Assert.Null((await Order(pending)).Destination);
        Assert.Equal("10", (await fixture.OwnerA.GetFromJsonAsync<OrderResponse>(Root + "/orders/" + first.Id))!.Address.AddressDetails.Number);
        var confirmed = await Read<CustomerResponse>(await fixture.OwnerA.PutAsJsonAsync(Root + "/customers/" + c.Id, Edit(pending) with {
            Addresses = [Request(pending.Addresses[0]) with { Location = new(-23.58, -46.65, "manual", nextAddress) }] }));
        Assert.Equal(-23.58, (await Order(confirmed)).Destination!.Latitude);
    }

    [Fact]
    public async Task Editing_an_order_keeps_its_point_until_the_selected_address_changes()
    {
        var c = await Create(); var order = await Order(c);
        var a = Request(c.Addresses[0]);
        await Read<CustomerResponse>(await fixture.OwnerA.PutAsJsonAsync(Root + "/customers/" + c.Id, Edit(c) with {
            Addresses = [a with { Location = a.Location! with { Latitude = -23.57 } }] }));
        var line = order.Items[0];
        var details = new OrderDetailsRequest(order.UnitId, order.CustomerId, order.CustomerAddressId, "whatsapp", "on_delivery", "pix",
            [new(line.ProductId, line.Mode, line.Quantity, 0, line.ProductVersion)], "OBSERVAÇÃO");
        var edited = await Read<OrderResponse>(await fixture.OwnerA.PutAsJsonAsync(Root + "/orders/" + order.Id, new UpdateOrderRequest(Guid.NewGuid(), order.Version, details)));
        Assert.Equal(order.Destination, edited.Destination);
        // Identical address text on another customer must not preserve the previous customer's point.
        var other = await Create([Address(-23.58)]);
        var switched = await Read<OrderResponse>(await fixture.OwnerA.PutAsJsonAsync(Root + "/orders/" + order.Id, new UpdateOrderRequest(Guid.NewGuid(), edited.Version,
            details with { CustomerId = other.Id, CustomerAddressId = other.Addresses[0].Id })));
        Assert.Equal(-23.58, switched.Destination!.Latitude); Assert.Equal(edited.Destination!.Version + 1, switched.Destination.Version);
    }

    [Fact]
    public async Task Invalid_or_stale_points_are_rejected_but_coordinates_are_optional()
    {
        foreach (var location in new[] {
            new CustomerAddressLocationRequest(91, -46, "manual", Home), new(-23, 181, "manual", Home),
            new(-23, -46, "unknown", Home), new(-23, -46, "manual", null), new(-23, -46, "manual", Home with { Number = "99" }) })
        {
            var response = await fixture.OwnerA.PostAsJsonAsync(Root + "/customers", new CreateCustomerRequest("INVALIDO", "41999997779", [Address() with { Location = location }]));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        var c = await Create([Address(null)]); Assert.Null(c.Addresses[0].Location); Assert.Null((await Order(c)).Destination);
        await using var connection = new NpgsqlConnection(fixture.RuntimeConnection); await connection.OpenAsync();
        await using var tx = await connection.BeginTransactionAsync();
        var context = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenant, true)", connection);
        context.Parameters.AddWithValue("tenant", fixture.CompanyA.Id.ToString()); await context.ExecuteNonQueryAsync();
        var invalid = new NpgsqlCommand("UPDATE customer_addresses SET latitude = 91, longitude = -46, location_provider = 'manual', location_confirmed_at = now() WHERE id = @id", connection);
        invalid.Parameters.AddWithValue("id", c.Addresses[0].Id);
        var exception = await Assert.ThrowsAsync<PostgresException>(() => invalid.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState); Assert.Equal("ck_customer_address_location", exception.ConstraintName);
    }

    [Fact]
    public async Task Draft_search_validates_address_and_permissions_and_saved_points_avoid_new_lookups()
    {
        var fake = new FakeGeocoder();
        await using var factory = fixture.Factory.WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<IAddressGeocoder>(fake)));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        var csrf = (await client.GetFromJsonAsync<AccessFixture.Csrf>("/api/v1/auth/csrf"))!;
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf.Token);
        var token = await Read<JsonElement>(await client.PostAsJsonAsync("/api/v1/auth/company-login?useCookies=false", new { phoneNumber = "41900000001", password = "Test-Only-Strong-Password-2026!" }));
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN"); client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.GetProperty("accessToken").GetString());
        var path = Root + "/customers/address-location/search";
        var result = await Read<GeocodingCandidate[]>(await client.PostAsJsonAsync(path, Home));
        Assert.Equal("01001-000", Assert.Single(result).PostalCode);
        Assert.Equal(new GeocodingAddress("01001000", "PRAÇA DA SÉ", "10", "SÃO PAULO", "SP"), Assert.Single(fake.Queries));
        var c = await Create(client: client); await Order(c, client: client); await Order(c, client: client);
        Assert.Single(fake.Queries);
        fake.MismatchOnly = true;
        Assert.Empty(await Read<GeocodingCandidate[]>(await client.PostAsJsonAsync(path, Home)));
        fake.MismatchOnly = false;
        var order = await Order(c, client: client);
        var destinations = await Read<GeocodingCandidate[]>(await client.PostAsync(Root + $"/orders/{order.Id}/destination/search", null));
        Assert.Equal("01001-000", Assert.Single(destinations).PostalCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(path, Home with { Street = new string('x', 161) })).StatusCode);
        Assert.Equal(3, fake.Queries.Count);
        fake.Fail = true; Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync(path, Home)).StatusCode);
        fake.Enabled = false; Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync(path, Home)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.PostAsJsonAsync(path, Home)).StatusCode);
        var person = await fixture.NewUserAsync(); using var driver = person.Client;
        var role = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!.Single(r => r.Name == "Entregador");
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(person.Id, role.Id, false, [fixture.CompanyA.InitialUnitId]))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await driver.PostAsJsonAsync(path, Home)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await driver.GetAsync(Root + "/customers/address-location/config")).StatusCode);
    }

    private sealed class FakeGeocoder : IAddressGeocoder
    {
        public bool Enabled = true, Fail, MismatchOnly;
        public bool Available => Enabled;
        public List<GeocodingAddress> Queries { get; } = [];
        public Task<AddressCandidate[]> SearchAsync(GeocodingAddress address, CancellationToken ct)
        {
            Queries.Add(address);
            if (Fail) throw new HttpRequestException("Test outage");
            AddressCandidate[] mismatches = [new(-23.56, -46.64, "Outro endereço", "building", "01002-000"), new(-23.57, -46.65, "Endereço sem CEP", "building")];
            return Task.FromResult<AddressCandidate[]>(MismatchOnly ? mismatches : [..mismatches, new(-23.55, -46.63, "Praça da Sé, São Paulo", "building", "01001-000")]);
        }
    }
}
