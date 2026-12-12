using Microsoft.EntityFrameworkCore;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Domain.Access;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Endpoints;

public static class OverviewEndpoints
{
    private static readonly TimeZoneInfo BusinessZone = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    public static void MapOverviewEndpoints(this RouteGroupBuilder tenant) => tenant.MapGet("/overview", Get);

    private static async Task<IResult> Get(Guid? unitId, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, BusinessZone).DateTime);
        var start = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(TimeOnly.MinValue), BusinessZone));
        var end = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(date.AddDays(1).ToDateTime(TimeOnly.MinValue), BusinessZone));
        var readOrders = ctx.HasPermission(Permissions.OrdersRead);
        var readShifts = ctx.HasPermission(Permissions.ShiftsRead);
        // The scope filter supplies the tenant transaction/RLS; every source also retains its EF tenant filter.
        var unitsQuery = db.Units.AsNoTracking().Where(u => ctx.AllUnits || ctx.UnitIds.Contains(u.Id));
        if (unitId.HasValue && (!ctx.CanAccessUnit(unitId.Value) || !await unitsQuery.AnyAsync(u => u.Id == unitId.Value, ct)))
            return Results.NotFound();
        var units = ctx.HasPermission(Permissions.UnitsRead) || readOrders || readShifts
            ? await unitsQuery.OrderByDescending(u => u.IsActive).ThenBy(u => u.Name).ThenBy(u => u.Id)
                .Select(u => new OverviewUnitResponse(u.Id, u.Name, u.IsActive)).ToArrayAsync(ct) : [];
        var selected = unitId ?? units.FirstOrDefault()?.Id;
        if (!selected.HasValue)
            return Results.Ok(new OverviewResponse(now, date, BusinessZone.Id, null, units, null, [], null, null, null));

        OverviewOrderCounts? counts = null;
        OverviewOrderResponse[] activeOrders = [];
        if (readOrders)
        {
            var orders = db.Orders.AsNoTracking().Where(o => o.UnitId == selected.Value);
            counts = await orders.GroupBy(_ => 1).Select(g => new OverviewOrderCounts(
                g.Count(o => o.Status == "pending"), g.Count(o => o.Status == "assigned"), g.Count(o => o.Status == "in_delivery"),
                g.Count(o => o.Status == "delivered" && o.DeliveredAt >= start && o.DeliveredAt < end),
                g.Count(o => o.Status == "cancelled" && o.CancelledAt >= start && o.CancelledAt < end)))
                .SingleOrDefaultAsync(ct) ?? new(0, 0, 0, 0, 0);
            // Only this bounded preview needs item data; totals are aggregated over all visible orders.
            var preview = await orders.Where(o => o.Status == "pending" || o.Status == "assigned" || o.Status == "in_delivery")
                .OrderBy(o => o.Status == "pending" ? 0 : o.Status == "assigned" ? 1 : 2).ThenBy(o => o.CreatedAt).ThenBy(o => o.Id)
                .Take(5).Include(o => o.Items).AsSplitQuery().ToArrayAsync(ct);
            var progress = await OrderEndpoints.DeliveryProgress(db, preview, ct);
            activeOrders = preview.Select(o => new OverviewOrderResponse(o.Id, o.Number, o.CustomerName, o.Status, o.CreatedAt, progress[o.Id])).ToArray();
        }

        OverviewShiftsResponse? shifts = null;
        if (readShifts)
        {
            var active = db.OperationalShifts.AsNoTracking().Where(s => s.UnitId == selected.Value && s.Status != "closed");
            var totals = await active.GroupBy(_ => 1).Select(g => new {
                Open = g.Count(s => s.Status == "open"), Closing = g.Count(s => s.Status == "closing"),
                Drivers = g.Where(s => s.Status == "open").Select(s => s.DriverUserId).Distinct().Count()
            }).SingleOrDefaultAsync(ct);
            var preview = await active.OrderBy(s => s.Status == "closing" ? 0 : 1).ThenBy(s => s.OpenedAt).ThenBy(s => s.Id).Take(5)
                .Select(s => new OverviewShiftResponse(s.Id, s.DriverName, s.VehicleName, s.VehiclePlate, s.Status, s.OpenedAt)).ToArrayAsync(ct);
            shifts = new(totals?.Open ?? 0, totals?.Closing ?? 0, totals?.Drivers ?? 0, preview);
        }

        OverviewPaymentResponse? payments = null;
        OverviewContainersResponse? containers = null;
        var readPayments = readOrders && ctx.HasPermission(Permissions.CustomerPaymentsRead);
        var readContainers = readOrders && ctx.HasPermission(Permissions.CustomerContainersRead);
        if (readPayments || readContainers)
        {
            var summary = await OrderObligations.Summary(OrderObligations.Query(db).Where(o => o.UnitId == selected.Value), ct);
            if (readPayments) payments = new(summary.PendingPayment, summary.PaymentOrders);
            if (readContainers) containers = new(summary.PendingContainers, summary.ContainerOrders);
        }
        return Results.Ok(new OverviewResponse(DateTimeOffset.UtcNow, date, BusinessZone.Id, selected, units, counts, activeOrders, shifts, payments, containers));
    }
}
