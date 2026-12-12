using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Domain.Customers;
using OnEntrega.Domain.Orders;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.IntegrationTests;

public sealed partial class OrderAssignmentTests
{
    private async Task<FinanceResponse> Finance(string from, string to, string extra = "")
    {
        fixture.Factory.Services.GetRequiredService<IOptions<ProblemDetailsOptions>>().Value.CustomizeProblemDetails = problem =>
            problem.ProblemDetails.Detail = problem.HttpContext.Features.Get<IExceptionHandlerFeature>()?.Error.ToString();
        return await Read<FinanceResponse>(await fixture.OwnerA.GetAsync(Root + $"/finance?from={from}&to={to}" + extra));
    }

    [Fact]
    public async Task Finance_counts_partial_delivery_and_both_receipt_sources_without_unfulfilled_orders_or_page_limits()
    {
        var (order, driver) = await UnpaidDelivery(partial: true); using var cleanup = driver;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo")).DateTime).ToString("yyyy-MM-dd");
        var receipt = new ReceiveOrderPaymentRequest(Guid.NewGuid(), 40m, 120m, "pix", "RECEBIMENTO PARCIAL");
        await Read<PaymentReceiptResponse>(await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/payments", receipt));
        // An idempotent retry must still contribute only once.
        await Read<PaymentReceiptResponse>(await fixture.OwnerA.PostAsJsonAsync(OrderPath(order) + "/payments", receipt));
        var report = await Finance(today, today, "&pageSize=1&view=receivables");
        Assert.Equal(120m, report.Summary.Sales); Assert.Equal(40m, report.Summary.Received);
        Assert.Equal(80m, report.Summary.Receivable); Assert.Equal(1, report.Summary.Orders);
        Assert.Equal(80m, Assert.Single(report.Items).Pending);
        var current = await Read<OrderResponse>(await fixture.OwnerA.GetAsync(OrderPath(order)));
        var next = current.Dispatches!.Single(d => d.Status == "assigned");
        var started = await Read<DeliveryReceiptResponse>(await driver.PostAsJsonAsync(OrderPath(order) + $"/dispatches/{next.Id}/start", new StartDeliveryRequest(Guid.NewGuid(), next.Version, DateTimeOffset.UtcNow)));
        await Read<DeliveryReceiptResponse>(await driver.PostAsJsonAsync(OrderPath(order) + $"/dispatches/{next.Id}/complete",
            new CompleteDeliveryRequest(Guid.NewGuid(), started.Version, DateTimeOffset.UtcNow, [new(next.Items[0].Id, 1, 0)], 70m, "cash")));
        report = await Finance(today, today, "&pageSize=1&view=sales");
        Assert.Equal(240m, report.Summary.Sales); Assert.Equal(110m, report.Summary.Received);
        Assert.Equal(130m, report.Summary.Receivable); Assert.Equal(1, report.Summary.Orders);
        Assert.Equal(2, report.Total); Assert.Single(report.Items);
        Assert.Equal(0m, report.Summary.OpeningReceivable);
        var day = Assert.Single(report.Days); Assert.Equal(240m, day.Sales); Assert.Equal(110m, day.Received);
        Assert.Equal(110m, report.Methods.Sum(m => m.Amount));
        report = await Finance(today, today, "&pageSize=1&view=receipts&page=2");
        Assert.Equal(2, report.Total); Assert.Single(report.Items); Assert.Equal(110m, report.Summary.Received);
        Assert.Equal("central", report.Items[0].Source); Assert.Equal(40m, report.Items[0].Amount);
    }

    [Fact]
    public async Task Finance_reconstructs_historical_balances_and_Brazil_midnight_without_rewriting_history()
    {
        var (shift, driver, member) = await Driver(); using var cleanup = driver;
        var (product, details) = await Catalog();
        var template = await Create(details); // Awaiting goods do not count as sales or receivables.
        var context = new TenantContext();
        await using (var db = fixture.OpenRuntimeContext(context))
        await using (var tx = await TenantTransaction.BeginAsync(db, fixture.UserA, default))
        {
            await TenantTransaction.SelectTenantAsync(db, context, fixture.CompanyA.Id, fixture.UserA, default);
            var original = await db.Orders.SingleAsync(o => o.Id == template.Id);
            var before = DateTimeOffset.Parse("2025-12-30T02:59:59Z"); // Dec 29 in Brasília
            var start = DateTimeOffset.Parse("2025-12-30T03:00:00Z");
            var end = DateTimeOffset.Parse("2025-12-31T03:00:00Z");
            // Historical fixtures are inserted already confirmed; immutable production records are never updated.
            var order = new Order { TenantId = fixture.CompanyA.Id, Id = Guid.NewGuid(), Number = 9000,
                UnitId = Unit, CustomerId = original.CustomerId, CustomerAddressId = original.CustomerAddressId,
                CustomerName = original.CustomerName, CustomerPhoneNumber = original.CustomerPhoneNumber,
                Address = new OrderAddress { Label = original.Address.Label, PostalCode = original.Address.PostalCode,
                    Street = original.Address.Street, Number = original.Address.Number, Neighborhood = original.Address.Neighborhood,
                    City = original.Address.City, State = original.Address.State }, Source = original.Source, PaymentTiming = "later", PaymentMethod = "pix",
                AllowPayLaterSnapshot = true, CreditPolicyVersion = original.CreditPolicyVersion,
                AllowContainerReturnLaterSnapshot = true, ContainerPolicyVersion = original.ContainerPolicyVersion,
                AssignedShiftId = shift.Id, AssignedByMembershipId = member.Id, AssignedAt = before.AddHours(-1),
                AssignedDriverName = shift.DriverName, AssignedVehicleName = shift.VehicleName, AssignedVehiclePlate = shift.VehiclePlate,
                Total = 240m, Status = "delivered", CreatedAt = before.AddHours(-1), UpdatedAt = start, DeliveredAt = start };
            order.Items.Add(new OrderItem { TenantId = order.TenantId, OrderId = order.Id, ProductId = product.Id,
                ProductName = product.Name, ProductCode = product.Code, Mode = "exchange", ProductVersion = product.Version,
                Quantity = 2, UnitPrice = 120m, LineTotal = 240m });
            OrderDispatch Trip(int number, DateTimeOffset at, decimal paid, string method) => new() {
                TenantId = order.TenantId, Id = Guid.NewGuid(), OrderId = order.Id, UnitId = Unit, Number = number,
                ShiftId = shift.Id, ActorMembershipId = member.Id, DriverName = shift.DriverName,
                VehicleName = shift.VehicleName, VehiclePlate = shift.VehiclePlate, AssignedAt = before.AddHours(-1),
                Status = "delivered", StartedAt = at.AddSeconds(-1), StartedOnDeviceAt = at.AddSeconds(-1),
                DeliveredAt = at, DeliveredOnDeviceAt = at.AddDays(-1), DeliveredAmount = 120m, PaidAmount = paid, PaymentMethod = method };
            order.Dispatches.AddRange([Trip(1, before, 20m, "cash"), Trip(2, start, 30m, "pix")]);
            db.Orders.Add(order); await db.SaveChangesAsync();
            db.OrderPayments.AddRange(new OrderPayment { TenantId = order.TenantId, Id = Guid.NewGuid(), OrderId = order.Id, UnitId = Unit,
                    Amount = 40m, Method = "card", Notes = "RECIBO ANTERIOR AO LIMITE", ActorMembershipId = member.Id, ActorName = "TESTE", ReceivedAt = end.AddSeconds(-1) },
                new OrderPayment { TenantId = order.TenantId, Id = Guid.NewGuid(), OrderId = order.Id, UnitId = Unit,
                    Amount = 50m, Method = "pix", Notes = "RECIBO NO PROXIMO DIA", ActorMembershipId = member.Id, ActorName = "TESTE", ReceivedAt = end });
            await db.SaveChangesAsync(); await tx.CommitAsync();
        }
        var report = await Finance("2025-12-30", "2025-12-30", "&view=receivables");
        Assert.Equal(100m, report.Summary.OpeningReceivable); Assert.Equal(120m, report.Summary.Sales);
        Assert.Equal(70m, report.Summary.Received); Assert.Equal(150m, report.Summary.Receivable);
        Assert.Equal(1, report.Summary.PendingOrders); Assert.Equal(150m, Assert.Single(report.Items).Pending);
        Assert.Equal(90m, report.Items[0].Received);
        var day = Assert.Single(report.Days); Assert.Equal(120m, day.Sales); Assert.Equal(70m, day.Received);
        report = await Finance("2025-12-31", "2025-12-31", "&view=receipts");
        Assert.Equal(0m, report.Summary.Sales); Assert.Equal(50m, report.Summary.Received);
        Assert.Equal(150m, report.Summary.OpeningReceivable); Assert.Equal(100m, report.Summary.Receivable);
        Assert.Equal("pix", Assert.Single(report.Items).Method);
        report = await Finance("2025-12-29", "2025-12-31", "&pageSize=1");
        Assert.Equal(240m, report.Summary.Sales); Assert.Equal(140m, report.Summary.Received);
        Assert.Equal(1, report.Summary.Orders); Assert.Equal(2, report.Total); Assert.Single(report.Items);
    }

    [Fact]
    public async Task Finance_enforces_permissions_authorized_units_tenant_isolation_and_valid_periods()
    {
        var (order, driver) = await UnpaidDelivery(); using var cleanup = driver;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo")).DateTime).ToString("yyyy-MM-dd");
        var query = $"/finance?from={today}&to={today}";
        var ownerReport = await Finance(today, today);
        Assert.Equal(240m, ownerReport.Summary.Sales); Assert.Equal(240m, ownerReport.Summary.Receivable);
        Assert.Equal(HttpStatusCode.Forbidden, (await driver.GetAsync(Root + query)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerB.GetAsync(Root + query)).StatusCode);
        var other = await Read<UnitResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/units", new CreateUnitRequest("RESTRITA", "RUA TESTE")));
        var person = await fixture.NewUserAsync(); using var limited = person.Client;
        var role = (await fixture.OwnerA.GetFromJsonAsync<RoleResponse[]>(Root + "/roles"))!.Single(r => r.Name == "Atendente");
        await Read<MemberResponse>(await fixture.OwnerA.PostAsJsonAsync(Root + "/members", new AddMemberRequest(person.Id, role.Id, false, [other.Id])));
        var report = await Read<FinanceResponse>(await limited.GetAsync(Root + query));
        Assert.Equal(other.Id, Assert.Single(report.Units).Id); Assert.Equal(0m, report.Summary.Sales);
        Assert.Empty(report.Items); Assert.Equal(0m, report.Summary.Receivable);
        Assert.Equal(HttpStatusCode.NotFound, (await limited.GetAsync(Root + query + "&unitId=" + Unit)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.OwnerA.GetAsync(Root + query + "&unitId=" + fixture.CompanyB.InitialUnitId)).StatusCode);
        foreach (var suffix in new[] { "&page=0", "&pageSize=101", "&view=profit", "&page=2147483647" })
            Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.GetAsync(Root + query + suffix)).StatusCode);
        foreach (var period in new[] { "from=2025-12-31&to=2025-12-30", "from=2024-01-01&to=2025-12-31", "from=2099-01-01&to=2099-01-02", "from=oops&to=2025-01-01" })
            Assert.Equal(HttpStatusCode.BadRequest, (await fixture.OwnerA.GetAsync(Root + "/finance?" + period)).StatusCode);
    }
}
