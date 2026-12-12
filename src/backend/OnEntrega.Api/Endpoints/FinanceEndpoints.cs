using Microsoft.EntityFrameworkCore;
using OnEntrega.Api.Tenancy;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Domain.Access;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Endpoints;

public static class FinanceEndpoints
{
    private static readonly TimeZoneInfo BusinessZone = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    public static void MapFinanceEndpoints(this RouteGroupBuilder tenant) => tenant.MapGet("/finance", Get)
        .AddEndpointFilter(new PermissionFilter(Permissions.OrdersRead))
        .AddEndpointFilter(new PermissionFilter(Permissions.CustomerPaymentsRead));

    private sealed class Receipt
    {
        public Guid Id { get; set; }
        public Guid OrderId { get; set; }
        public DateTimeOffset At { get; set; }
        public decimal Amount { get; set; }
        public string Method { get; set; } = "";
        public string Source { get; set; } = "";
    }

    private static async Task<IResult> Get(DateOnly from, DateOnly to, Guid? unitId, string? view, int? page, int? pageSize,
        AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, BusinessZone).DateTime);
        var number = page ?? 1; var size = pageSize ?? 20; view ??= "sales";
        if (from < new DateOnly(2000, 1, 1) || to < from || to > today || to.DayNumber - from.DayNumber > 365
            || number < 1 || size is < 1 or > 100 || number > int.MaxValue / size || view is not ("sales" or "receipts" or "receivables"))
            return Results.Problem(statusCode: 400, title: "Informe um período de até 366 dias, sem datas futuras, e uma página válida.");

        var units = await db.Units.AsNoTracking().Where(u => ctx.AllUnits || ctx.UnitIds.Contains(u.Id))
            .OrderByDescending(u => u.IsActive).ThenBy(u => u.Name).ThenBy(u => u.Id)
            .Select(u => new OverviewUnitResponse(u.Id, u.Name, u.IsActive)).ToArrayAsync(ct);
        if (unitId.HasValue && !units.Any(u => u.Id == unitId.Value)) return Results.NotFound();
        var start = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(from.ToDateTime(TimeOnly.MinValue), BusinessZone));
        var end = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(to.AddDays(1).ToDateTime(TimeOnly.MinValue), BusinessZone));
        // A fixed cutoff also keeps later concurrent confirmations out of this report.
        if (end > now) end = now;
        var orders = db.Orders.AsNoTracking().Where(o => (!unitId.HasValue || o.UnitId == unitId.Value)
            && (ctx.AllUnits || ctx.UnitIds.Contains(o.UnitId)));
        var deliveries = from d in db.OrderDispatches.AsNoTracking() join o in orders on d.OrderId equals o.Id
            where d.Status == "delivered" && d.DeliveredAt < end select d;
        var receipts = deliveries.Where(d => d.PaidAmount > 0).Select(d => new Receipt {
            Id = d.Id, OrderId = d.OrderId, At = d.DeliveredAt!.Value, Amount = d.PaidAmount, Method = d.PaymentMethod!, Source = "delivery"
        }).Concat(from p in db.OrderPayments.AsNoTracking() join o in orders on p.OrderId equals o.Id
            where p.ReceivedAt < end select new Receipt { Id = p.Id, OrderId = p.OrderId, At = p.ReceivedAt, Amount = p.Amount, Method = p.Method, Source = "central" });

        var sold = await deliveries.GroupBy(_ => 1).Select(g => new {
            Opening = g.Where(d => d.DeliveredAt < start).Sum(d => d.DeliveredAmount),
            Period = g.Where(d => d.DeliveredAt >= start).Sum(d => d.DeliveredAmount),
            Orders = g.Where(d => d.DeliveredAt >= start && d.DeliveredAmount > 0).Select(d => d.OrderId).Distinct().Count()
        }).SingleOrDefaultAsync(ct);
        var collected = await receipts.GroupBy(_ => 1).Select(g => new {
            Opening = g.Where(p => p.At < start).Sum(p => p.Amount), Period = g.Where(p => p.At >= start).Sum(p => p.Amount)
        }).SingleOrDefaultAsync(ct);
        var balances = from o in orders
            let delivered = o.Dispatches.Where(d => d.Status == "delivered" && d.DeliveredAt < end).Sum(d => (decimal?)d.DeliveredAmount) ?? 0m
            let paid = o.Dispatches.Where(d => d.Status == "delivered" && d.DeliveredAt < end).Sum(d => (decimal?)d.PaidAmount) ?? 0m
            let later = db.OrderPayments.Where(p => p.OrderId == o.Id && p.ReceivedAt < end).Sum(p => (decimal?)p.Amount) ?? 0m
            where delivered - paid - later > 0
            select new { Order = o, Delivered = delivered, Received = paid + later, Pending = delivered - paid - later };
        var pendingOrders = await balances.CountAsync(ct);
        var opening = (sold?.Opening ?? 0) - (collected?.Opening ?? 0);
        var sales = sold?.Period ?? 0; var received = collected?.Period ?? 0;

        // PostgreSQL groups in the business timezone; only at most 366 daily aggregates leave the database.
        var dailySales = await deliveries.Where(d => d.DeliveredAt >= start)
            .GroupBy(d => TimeZoneInfo.ConvertTimeBySystemTimeZoneId(d.DeliveredAt!.Value.UtcDateTime, "America/Sao_Paulo").Date)
            .Select(g => new { Date = g.Key, Amount = g.Sum(d => d.DeliveredAmount) }).ToArrayAsync(ct);
        var dailyReceipts = await receipts.Where(p => p.At >= start)
            .GroupBy(p => TimeZoneInfo.ConvertTimeBySystemTimeZoneId(p.At.UtcDateTime, "America/Sao_Paulo").Date)
            .Select(g => new { Date = g.Key, Amount = g.Sum(p => p.Amount) }).ToArrayAsync(ct);
        var salesByDate = dailySales.ToDictionary(d => DateOnly.FromDateTime(d.Date), d => d.Amount);
        var receiptsByDate = dailyReceipts.ToDictionary(d => DateOnly.FromDateTime(d.Date), d => d.Amount);
        var days = Enumerable.Range(0, to.DayNumber - from.DayNumber + 1).Select(i => from.AddDays(i))
            .Select(d => new FinanceDay(d, salesByDate.GetValueOrDefault(d), receiptsByDate.GetValueOrDefault(d))).ToArray();
        var methods = await receipts.Where(p => p.At >= start).GroupBy(p => p.Method)
            .Select(g => new { Method = g.Key, Amount = g.Sum(p => p.Amount) }).OrderByDescending(p => p.Amount).ThenBy(p => p.Method)
            .Select(p => new FinanceMethod(p.Method, p.Amount)).ToArrayAsync(ct);

        IQueryable<FinanceEntry> entries;
        if (view == "receivables")
            entries = from b in balances join u in db.Units on b.Order.UnitId equals u.Id
                orderby b.Order.CreatedAt, b.Order.Id
                select new FinanceEntry(b.Order.Id, b.Order.Id, b.Order.Number, b.Order.CustomerName, u.Name,
                    null, b.Delivered, b.Received, b.Pending, null, null);
        else if (view == "receipts")
            entries = from p in receipts join o in orders on p.OrderId equals o.Id join u in db.Units on o.UnitId equals u.Id
                where p.At >= start orderby p.At descending, p.Id descending
                select new FinanceEntry(p.Id, o.Id, o.Number, o.CustomerName, u.Name, p.At, p.Amount, null, null, p.Method, p.Source);
        else
            entries = from d in deliveries join o in orders on d.OrderId equals o.Id join u in db.Units on o.UnitId equals u.Id
                where d.DeliveredAt >= start && d.DeliveredAmount > 0 orderby d.DeliveredAt descending, d.Id descending
                select new FinanceEntry(d.Id, o.Id, o.Number, o.CustomerName, u.Name, d.DeliveredAt, d.DeliveredAmount, null, null, null, null);
        var total = await entries.CountAsync(ct);
        var rows = await entries.Skip((number - 1) * size).Take(size).ToArrayAsync(ct);
        return Results.Ok(new FinanceResponse(now, from, to, BusinessZone.Id, units,
            new(sales, sold?.Orders ?? 0, received, opening, opening + sales - received, pendingOrders), days, methods,
            view, rows, total, number, size));
    }
}
