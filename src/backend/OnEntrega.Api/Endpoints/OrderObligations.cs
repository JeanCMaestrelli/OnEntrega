using Microsoft.EntityFrameworkCore;
using OnEntrega.Contracts.V1;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Endpoints;

internal sealed class OrderBalance
{
    public Guid OrderId { get; init; }
    public Guid CustomerId { get; init; }
    public Guid UnitId { get; init; }
    public long Number { get; init; }
    public string Status { get; init; } = "";
    public DateTimeOffset CreatedAt { get; init; }
    public decimal Total { get; init; }
    public decimal DeliveredAmount { get; init; }
    public decimal ReceivedAmount { get; init; }
    public decimal PendingPayment { get; init; }
    public long PendingContainers { get; init; }
    public int ReceiptCount { get; init; }
    public OrderObligationsResponse Response() => new(DeliveredAmount, ReceivedAmount, PendingPayment, PendingContainers, ReceiptCount);
}

internal static class OrderObligations
{
    // All sources retain EF tenant filters and PostgreSQL RLS. Aggregate before paging;
    // use actual delivered value, never the value of products still awaiting delivery.
    internal static IQueryable<OrderBalance> Query(AppDbContext db) =>
        from order in db.Orders.AsNoTracking()
        let delivered = order.Dispatches.Sum(d => (decimal?)d.DeliveredAmount) ?? 0m
        let atDelivery = order.Dispatches.Sum(d => (decimal?)d.PaidAmount) ?? 0m
        let later = db.OrderPayments.Where(p => p.OrderId == order.Id).Sum(p => (decimal?)p.Amount) ?? 0m
        select new OrderBalance {
            OrderId = order.Id, CustomerId = order.CustomerId, UnitId = order.UnitId, Number = order.Number,
            Status = order.Status, CreatedAt = order.CreatedAt, Total = order.Total,
            DeliveredAmount = delivered, ReceivedAmount = atDelivery + later, PendingPayment = delivered - atDelivery - later,
            ReceiptCount = db.OrderPayments.Count(p => p.OrderId == order.Id),
            PendingContainers = (from debt in db.ContainerDebts join dispatch in db.OrderDispatches on debt.DispatchId equals dispatch.Id
                where dispatch.OrderId == order.Id select (long?)debt.Quantity - debt.ReturnedQuantity).Sum() ?? 0L
        };

    internal static async Task<OrderObligationsSummary> Summary(IQueryable<OrderBalance> query, CancellationToken ct) =>
        await query.GroupBy(_ => 1).Select(g => new OrderObligationsSummary(g.Count(o => o.PendingPayment > 0),
            g.Sum(o => o.PendingPayment), g.Count(o => o.PendingContainers > 0), g.Sum(o => o.PendingContainers))).SingleOrDefaultAsync(ct)
        ?? new(0, 0, 0, 0);
}
