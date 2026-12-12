using System.Net;
using System.Net.Http.Json;
using OnEntrega.Contracts.V1;

namespace OnEntrega.IntegrationTests;

public sealed class OverviewTests : IAsyncLifetime
{
    private readonly AccessFixture fixture = new();
    private string Root => $"/api/v1/tenants/{fixture.CompanyA.Id}";
    public Task InitializeAsync() => fixture.InitializeAsync();
    public Task DisposeAsync() => fixture.DisposeAsync();
    private static async Task<T> Read<T>(HttpResponseMessage reply)
    {
        Assert.True(reply.IsSuccessStatusCode, $"{reply.StatusCode}: {await reply.Content.ReadAsStringAsync()}");
        return (await reply.Content.ReadFromJsonAsync<T>())!;
    }
    private async Task<(ProductResponse Product, OrderDetailsRequest Details)> Catalog(HttpClient owner, string root, Guid unit)
    {
        var product = await Read<ProductResponse>(await owner.PostAsJsonAsync(root + "/products", new CreateProductRequest("AGUA20", "AGUA 20L", 12m, 40m, 28m)));
        var customer = await Read<CustomerResponse>(await owner.PostAsJsonAsync(root + "/customers", new CreateCustomerRequest("CLIENTE DA OPERACAO", "41999997777",
            [new(null, "CASA", new("80000000", "RUA TESTE", "10", "CENTRO", "CURITIBA", "PR"), true)], true, AllowContainerReturnLater: true)));
        return (product, new(unit, customer.Id, customer.Addresses[0].Id, "whatsapp", "later", "pix", [new(product.Id, "exchange", 2, 1, product.Version)]));
    }
    private async Task<OrderResponse> Create(OrderDetailsRequest details) => await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/orders", new CreateOrderRequest(Guid.NewGuid(), details)));
    private async Task<OverviewResponse> Overview(Guid? unit = null) => await Read<OverviewResponse>(await fixture.OwnerA.GetAsync(Root + "/overview" + (unit.HasValue ? "?unitId=" + unit : "")));

    [Fact]
    public async Task Overview_aggregates_real_deliveries_debts_and_shifts_without_preview_limits_and_uses_Brazil_business_date()
    {
        var unit = fixture.CompanyA.InitialUnitId;
        var other = await Read<UnitResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("OUTRA FILIAL", "RUA OUTRA, 20")));
        var (product, details) = await Catalog(fixture.OwnerA, Root, unit);
        var vehicle = await Read<VehicleResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/vehicles", new CreateVehicleRequest("MOTO", "OVR1A23", "motorcycle", unit)));
        var shift = await Read<ShiftResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/shifts", new OpenShiftRequest(Guid.NewGuid(), unit, vehicle.Id)));
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/inventory/movements", new CreateStockMovementRequest(Guid.NewGuid(), unit, product.Id, "entry", 10, 0, "INICIAL", 0))).EnsureSuccessStatusCode();
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/cargo", new TransferCargoRequest(Guid.NewGuid(), product.Id, "load", 2, 0, "CARGA", 0, 1))).EnsureSuccessStatusCode();
        var order = await Create(details);
        var path = Root + $"/orders/{order.Id}";
        var assigned = await Read<OrderResponse>(await fixture.OwnerA.PostAsJsonAsync(path + "/assign", new AssignOrderRequest(Guid.NewGuid(), shift.Id, order.Version)));
        var first = assigned.Dispatches![0];
        var started = await Read<DeliveryReceiptResponse>(await fixture.OwnerA.PostAsJsonAsync(path + $"/dispatches/{first.Id}/start", new StartDeliveryRequest(Guid.NewGuid(), first.Version, DateTimeOffset.UtcNow)));
        var partial = await Read<DeliveryReceiptResponse>(await fixture.OwnerA.PostAsJsonAsync(path + $"/dispatches/{first.Id}/complete", new CompleteDeliveryRequest(Guid.NewGuid(), started.Version, DateTimeOffset.UtcNow, [new(first.Items[0].Id, 1, 0)], 0, "unspecified")));
        var summary = await Overview(unit);
        Assert.Equal(1, summary.Orders!.InDelivery);
        var preview = Assert.Single(summary.ActiveOrders);
        Assert.Equal(1, preview.DeliveryProgress.DeliveredQuantity); Assert.Equal(1, preview.DeliveryProgress.PendingQuantity);
        Assert.Equal(12m, summary.Payments!.Amount); Assert.Equal(1, summary.Payments.Orders);
        Assert.Equal(1, summary.Containers!.Quantity); Assert.Equal(1, summary.Shifts!.ActiveDrivers);
        var next = partial.NextTrip!;
        started = await Read<DeliveryReceiptResponse>(await fixture.OwnerA.PostAsJsonAsync(path + $"/dispatches/{next.Id}/start", new StartDeliveryRequest(Guid.NewGuid(), next.Version, DateTimeOffset.UtcNow)));
        (await fixture.OwnerA.PostAsJsonAsync(path + $"/dispatches/{next.Id}/complete", new CompleteDeliveryRequest(Guid.NewGuid(), started.Version, DateTimeOffset.UtcNow, [new(next.Items[0].Id, 1, 0)], 0, "unspecified"))).EnsureSuccessStatusCode();
        for (var i = 0; i < 7; i++) await Create(details);
        for (var i = 0; i < 2; i++) await Create(details with { UnitId = other.Id });
        summary = await Overview(unit);
        Assert.Equal(7, summary.Orders!.Pending); Assert.Equal(5, summary.ActiveOrders.Length);
        Assert.All(summary.ActiveOrders, row => Assert.Equal("pending", row.Status));
        Assert.Equal(1, summary.Orders.DeliveredToday); Assert.Equal(24m, summary.Payments!.Amount); Assert.Equal(2, summary.Containers!.Quantity);
        var otherSummary = await Overview(other.Id);
        Assert.Equal(2, otherSummary.Orders!.Pending); Assert.Equal(0m, otherSummary.Payments!.Amount); Assert.Equal(0, otherSummary.Shifts!.Open);
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");
        Assert.Equal("America/Sao_Paulo", summary.TimeZone);
        Assert.Equal(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(summary.GeneratedAt, zone).DateTime), summary.BusinessDate);
        shift = (await fixture.OwnerA.GetFromJsonAsync<ShiftResponse[]>(Root + "/shifts?unitId=" + unit))!.Single();
        (await fixture.OwnerA.PostAsJsonAsync(Root + $"/shifts/{shift.Id}/close-requests", new RequestShiftCloseRequest(shift.Version))).EnsureSuccessStatusCode();
        summary = await Overview(unit);
        Assert.Equal(0, summary.Shifts!.Open); Assert.Equal(1, summary.Shifts.Closing); Assert.Equal(0, summary.Shifts.ActiveDrivers);
    }

    [Fact]
    public async Task Overview_is_scoped_to_company_authorized_units_and_each_data_permission()
    {
        var unit = fixture.CompanyA.InitialUnitId;
        var other = await Read<UnitResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("FILIAL RESTRITA", "RUA TESTE, 20")));
        var (_, details) = await Catalog(fixture.OwnerA, Root, unit);
        await Create(details); await Create(details); await Create(details with { UnitId = other.Id });
        var foreignRoot = $"/api/v1/tenants/{fixture.CompanyB.Id}";
        var (_, foreignDetails) = await Catalog(fixture.OwnerB, foreignRoot, fixture.CompanyB.InitialUnitId);
        (await fixture.OwnerB.PostAsJsonAsync(foreignRoot + "/orders", new CreateOrderRequest(Guid.NewGuid(), foreignDetails))).EnsureSuccessStatusCode();
        var roles = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!;
        var limited = await fixture.NewUserAsync(); using var limitedClient = limited.Client;
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(limited.Id, roles.Single(r => r.Name == "Administrador").Id, false, [other.Id]))).EnsureSuccessStatusCode();
        var summary = await Read<OverviewResponse>(await limitedClient.GetAsync(Root + "/overview"));
        Assert.Equal(other.Id, Assert.Single(summary.Units).Id); Assert.Equal(other.Id, summary.UnitId);
        Assert.Equal(1, summary.Orders!.Pending); Assert.Single(summary.ActiveOrders);
        Assert.Equal(HttpStatusCode.NotFound, (await limitedClient.GetAsync(Root + "/overview?unitId=" + unit)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await limitedClient.GetAsync(Root + "/overview?unitId=" + fixture.CompanyB.InitialUnitId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await limitedClient.GetAsync(foreignRoot + "/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.GetAsync(Root + "/overview")).StatusCode);
        var driver = await fixture.NewUserAsync(); using var driverClient = driver.Client;
        (await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(driver.Id, roles.Single(r => r.Name == "Entregador").Id, false, [other.Id]))).EnsureSuccessStatusCode();
        summary = await Read<OverviewResponse>(await driverClient.GetAsync(Root + "/overview"));
        Assert.Null(summary.Orders); Assert.Empty(summary.ActiveOrders); Assert.Null(summary.Shifts);
        Assert.Null(summary.Payments); Assert.Null(summary.Containers); Assert.Equal(other.Id, Assert.Single(summary.Units).Id);
        Assert.Equal(HttpStatusCode.NotFound, (await driverClient.GetAsync(Root + "/overview?unitId=" + Guid.NewGuid())).StatusCode);
    }
}
