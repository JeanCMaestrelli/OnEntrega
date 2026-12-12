using Microsoft.EntityFrameworkCore;
using OnEntrega.Contracts.V1;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Endpoints;

internal static class OrderCargoAvailability
{
    internal sealed class PendingRow
    {
        public Guid DispatchId { get; set; }
        public Guid ProductId { get; set; }
        public string ProductName { get; set; } = "";
        public string ProductKind { get; set; } = "container";
        public long MissingFull { get; set; }
        public long MissingEmpty { get; set; }
        public long InPossessionFull { get; set; }
        public long InPossessionEmpty { get; set; }
    }

    // Allocate the physical cargo once, in assignment order, before selecting the requested page.
    // Missing items stay derived from durable orders/cargo, so every replenishment resolves them automatically.
    internal static async Task<Dictionary<Guid, OrderCargoPendingResponse[]>> Pending(AppDbContext db, Guid[] orderIds, CancellationToken ct)
    {
        if (orderIds.Length == 0) return [];
        var tenantId = db.CurrentTenantId ?? throw new InvalidOperationException("Tenant scope is required.");
        var rows = await db.Database.SqlQuery<PendingRow>($"""
            WITH selected_shifts AS (
                SELECT DISTINCT shift_id FROM order_dispatches
                WHERE tenant_id = {tenantId} AND order_id = ANY({orderIds}) AND status IN ('assigned','in_delivery')
            ), demand AS (
                SELECT d.tenant_id, d.id, d.order_id, d.shift_id, d.assigned_at, di.product_id,
                    min(di.product_name) AS product_name,
                    CASE WHEN bool_and(di.mode = 'unit') THEN 'standard' ELSE 'container' END AS product_kind,
                    sum(CASE WHEN di.mode <> 'empty_container' THEN di.quantity ELSE 0 END)::bigint AS full_quantity,
                    sum(CASE WHEN di.mode = 'empty_container' THEN di.quantity ELSE 0 END)::bigint AS empty_quantity
                FROM order_dispatches d
                JOIN order_dispatch_items di ON di.tenant_id = d.tenant_id AND di.dispatch_id = d.id AND di.order_id = d.order_id
                WHERE d.tenant_id = {tenantId} AND d.status IN ('assigned','in_delivery')
                    AND d.shift_id IN (SELECT shift_id FROM selected_shifts)
                GROUP BY d.tenant_id, d.id, d.order_id, d.shift_id, d.assigned_at, di.product_id
            ), queued AS (
                SELECT d.*,
                    coalesce(sum(full_quantity) OVER previous, 0)::bigint AS prior_full,
                    coalesce(sum(empty_quantity) OVER previous, 0)::bigint AS prior_empty
                FROM demand d
                WINDOW previous AS (PARTITION BY shift_id, product_id ORDER BY assigned_at, id
                    ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING)
            )
            SELECT q.id AS "DispatchId", q.product_id AS "ProductId", q.product_name AS "ProductName", q.product_kind AS "ProductKind",
                coalesce(b.full_quantity, 0)::bigint AS "InPossessionFull",
                coalesce(b.empty_quantity, 0)::bigint AS "InPossessionEmpty",
                greatest(0, q.full_quantity - greatest(0, coalesce(b.full_quantity, 0)::bigint - q.prior_full))::bigint AS "MissingFull",
                greatest(0, q.empty_quantity - greatest(0, coalesce(b.empty_quantity, 0)::bigint - q.prior_empty))::bigint AS "MissingEmpty"
            FROM queued q LEFT JOIN shift_cargo_balances b
                ON b.tenant_id = q.tenant_id AND b.shift_id = q.shift_id AND b.product_id = q.product_id
            WHERE q.order_id = ANY({orderIds})
            ORDER BY q.product_name, q.product_id
            """).ToArrayAsync(ct);
        return rows.Where(r => r.MissingFull > 0 || r.MissingEmpty > 0).GroupBy(r => r.DispatchId)
            .ToDictionary(g => g.Key, g => g.Select(r => new OrderCargoPendingResponse(r.ProductId, r.ProductName,
                r.MissingFull, r.MissingEmpty, r.InPossessionFull, r.InPossessionEmpty, r.ProductKind)).ToArray());
    }
}
