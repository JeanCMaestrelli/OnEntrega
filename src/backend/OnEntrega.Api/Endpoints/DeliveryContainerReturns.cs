using Microsoft.EntityFrameworkCore;
using OnEntrega.Contracts.V1;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Endpoints;

internal static class DeliveryContainerReturns
{
    internal static async Task<Dictionary<Guid, PriorContainerReturnResponse[]>> Received(AppDbContext db, Guid[] dispatches, CancellationToken ct)
    {
        if (dispatches.Length == 0) return [];
        var rows = await (from entry in db.ContainerLedgerEntries.AsNoTracking()
            join movement in db.ShiftCargoMovements on entry.ShiftCargoMovementId equals movement.Id
            join debt in db.ContainerDebts on entry.DebtId equals debt.Id
            join product in db.Products on debt.ProductId equals product.Id
            where movement.DispatchId.HasValue && dispatches.Contains(movement.DispatchId.Value)
            group entry by new { DispatchId = movement.DispatchId!.Value, product.Id, product.Name } into g
            select new { g.Key.DispatchId, ProductId = g.Key.Id, g.Key.Name, Quantity = g.Sum(e => (long)e.Quantity) }).ToArrayAsync(ct);
        return rows.GroupBy(r => r.DispatchId).ToDictionary(g => g.Key,
            g => g.Select(r => new PriorContainerReturnResponse(r.ProductId, r.Name, r.Quantity)).ToArray());
    }
}
