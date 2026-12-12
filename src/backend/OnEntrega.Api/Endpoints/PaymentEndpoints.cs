using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnEntrega.Api.Tenancy;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Domain.Access;
using OnEntrega.Domain.Customers;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Endpoints;

public static class PaymentEndpoints
{
    public static void MapPaymentEndpoints(this RouteGroupBuilder tenant)
    {
        tenant.MapGet("/customers/{customerId:guid}/payments", List).AddEndpointFilter(new PermissionFilter(Permissions.CustomerPaymentsRead));
        tenant.MapGet("/customers/{customerId:guid}/payments/history", History).AddEndpointFilter(new PermissionFilter(Permissions.CustomerPaymentsRead));
        tenant.MapPost("/orders/{orderId:guid}/payments", Receive).AddEndpointFilter(new PermissionFilter(Permissions.CustomerPaymentsManage));
    }
    private static bool Page(int page, int size) => page > 0 && size is >= 1 and <= 100 && page <= int.MaxValue / size;
    private static async Task<bool> Accessible(Guid customerId, Guid unitId, AppDbContext db, TenantContext ctx, CancellationToken ct) =>
        ctx.CanAccessUnit(unitId) && await db.Units.AnyAsync(u => u.Id == unitId, ct) && await db.Customers.AnyAsync(c => c.Id == customerId, ct);
    private static async Task<IResult> List(Guid customerId, Guid unitId, Guid? orderId, string? status, int? page, int? pageSize, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        if (!await Accessible(customerId, unitId, db, ctx, ct)) return Results.NotFound();
        var number = page ?? 1; var size = pageSize ?? 20;
        if (!Page(number, size) || status is not (null or "pending" or "all")) return Results.BadRequest();
        var source = OrderObligations.Query(db).Where(o => o.CustomerId == customerId && o.UnitId == unitId && o.DeliveredAmount > 0);
        var summary = await OrderObligations.Summary(source, ct);
        var query = status == "all" ? source : source.Where(o => o.PendingPayment > 0);
        if (orderId.HasValue) query = query.Where(o => o.OrderId == orderId);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(o => o.CreatedAt).ThenBy(o => o.OrderId).Skip((number - 1) * size).Take(size)
            .Select(o => new CustomerPaymentOrderResponse(o.OrderId, o.Number, o.Status, o.CreatedAt, o.Total, o.DeliveredAmount, o.ReceivedAmount, o.PendingPayment)).ToArrayAsync(ct);
        return Results.Ok(new CustomerPaymentPage(rows, total, number, size, summary.PendingPayment, summary.PaymentOrders));
    }
    private static async Task<IResult> History(Guid customerId, Guid unitId, Guid? orderId, int? page, int? pageSize, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        if (!await Accessible(customerId, unitId, db, ctx, ct)) return Results.NotFound();
        var number = page ?? 1; var size = pageSize ?? 20;
        if (!Page(number, size)) return Results.BadRequest();
        var query = from receipt in db.OrderPayments.AsNoTracking() join order in db.Orders on receipt.OrderId equals order.Id
            where receipt.UnitId == unitId && order.CustomerId == customerId && (!orderId.HasValue || order.Id == orderId)
            orderby receipt.ReceivedAt descending, receipt.Id descending
            select new PaymentReceiptResponse(receipt.Id, receipt.OrderId, order.Number, receipt.Amount, receipt.Method, receipt.Notes, receipt.ActorName, receipt.ReceivedAt);
        return Results.Ok(new PaymentReceiptPage(await query.Skip((number - 1) * size).Take(size).ToArrayAsync(ct), await query.CountAsync(ct), number, size));
    }
    private static IResult Conflict(string code) => Results.Conflict(new { code });
    private static async Task<IResult> Receive(Guid orderId, ReceiveOrderPaymentRequest request, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        request = request with { Notes = RegistrationText.Upper(request.Notes) };
        if (request.OperationId == Guid.Empty || request.Amount <= 0 || request.Amount > 9999999999.99m || decimal.Round(request.Amount, 2) != request.Amount
            || request.ExpectedPendingPayment <= 0 || decimal.Round(request.ExpectedPendingPayment, 2) != request.ExpectedPendingPayment
            || !Validator.TryValidateObject(request, new ValidationContext(request), [], true))
            return Results.Problem(statusCode: 400, title: "Informe um valor positivo com até duas casas decimais, a forma de recebimento e uma observação.");
        var located = await db.Orders.AsNoTracking().Where(o => o.Id == orderId).Select(o => new { o.UnitId }).SingleOrDefaultAsync(ct);
        if (located is null || !ctx.CanAccessUnit(located.UnitId)) return Results.NotFound();
        // Serialize receipt submissions and driver confirmations on the same order.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM orders WHERE tenant_id = {ctx.TenantId!.Value} AND id = {orderId} FOR UPDATE", ct);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { orderId, request }))));
        var existing = await db.OrderPayments.AsNoTracking().SingleOrDefaultAsync(p => p.Id == request.OperationId, ct);
        if (existing is not null)
            return existing.OrderId == orderId && existing.RequestHash == hash
                ? Results.Ok(await Response(existing, db, ct)) : Conflict("payment_operation_conflict");
        var balance = await OrderObligations.Query(db).SingleAsync(o => o.OrderId == orderId, ct);
        if (balance.PendingPayment != request.ExpectedPendingPayment) return Conflict("payment_balance_conflict");
        if (request.Amount > balance.PendingPayment) return Conflict("payment_exceeds_pending");
        var actor = await (from member in db.Memberships join user in db.Users on member.UserId equals user.Id
            where member.Id == ctx.MembershipId select member.DisplayName ?? user.Name ?? user.UserName!).SingleAsync(ct);
        var receipt = new OrderPayment { TenantId = ctx.TenantId.Value, Id = request.OperationId, UnitId = located.UnitId, OrderId = orderId,
            Amount = request.Amount, Method = request.Method, Notes = request.Notes, RequestHash = hash, ActorMembershipId = ctx.MembershipId!.Value, ActorName = actor,
            ReceivedAt = new(DateTime.UtcNow.Ticks / 10 * 10, TimeSpan.Zero) };
        db.OrderPayments.Add(receipt);
        db.AuditEvents.Add(new AuditEvent { TenantId = receipt.TenantId, ActorUserId = ctx.UserId!.Value, EntityId = receipt.Id, Action = "order.payment.received" });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) { return Conflict("payment_operation_conflict"); }
        return Results.Created($"/api/v1/tenants/{receipt.TenantId}/customers/{balance.CustomerId}/payments/history?unitId={receipt.UnitId}", await Response(receipt, db, ct));
    }
    private static async Task<PaymentReceiptResponse> Response(OrderPayment receipt, AppDbContext db, CancellationToken ct) =>
        new(receipt.Id, receipt.OrderId, await db.Orders.Where(o => o.Id == receipt.OrderId).Select(o => o.Number).SingleAsync(ct),
            receipt.Amount, receipt.Method, receipt.Notes, receipt.ActorName, receipt.ReceivedAt);
}
