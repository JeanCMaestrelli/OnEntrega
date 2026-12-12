using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnEntrega.Api.Realtime;
using OnEntrega.Api.Tenancy;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Domain.Access;
using OnEntrega.Domain.Inventory;
using OnEntrega.Domain.Operations;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Endpoints;

public static class CargoEndpoints
{
    public static void MapCargoEndpoints(this RouteGroupBuilder tenant)
    {
        tenant.MapCargoReplenishmentEndpoints();
        tenant.MapGet("/shifts/{shiftId:guid}/cargo", Get);
        tenant.MapPost("/shifts/{shiftId:guid}/cargo", Transfer)
            .AddEndpointFilter(new PermissionFilter(Permissions.InventoryManage));
    }

    private static async Task<IResult> Get(Guid shiftId, int? page, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        var central = ctx.HasPermission(Permissions.ShiftsRead);
        if (!central && !ctx.HasPermission(Permissions.ShiftsOperate)) return Results.Forbid();
        var shift = await db.OperationalShifts.AsNoTracking().SingleOrDefaultAsync(s => s.Id == shiftId && (central || s.DriverUserId == ctx.UserId), ct);
        if (shift is null || !ctx.CanAccessUnit(shift.UnitId)) return Results.NotFound();
        var number = page ?? 1;
        if (number < 1 || number > int.MaxValue / 20) return Results.BadRequest();
        var reserved = await OrderAssignmentEndpoints.Reservations(db, [shiftId], ct);
        var balances = await (from b in db.ShiftCargoBalances.AsNoTracking()
            join p in db.Products on b.ProductId equals p.Id
            where b.ShiftId == shiftId orderby p.Name, p.Id
            select new CargoBalanceResponse(p.Id, p.Code, p.Name, b.FullQuantity, b.EmptyQuantity, b.Version, 0, 0, p.Kind)).ToArrayAsync(ct);
        var history = db.ShiftCargoMovements.AsNoTracking().Where(m => m.ShiftId == shiftId);
        var total = await history.CountAsync(ct);
        var movements = await (from m in history.OrderByDescending(m => m.OccurredAt).ThenByDescending(m => m.Id).Skip((number - 1) * 20).Take(20)
            join p in db.Products on m.ProductId equals p.Id
            join member in db.Memberships on m.ActorMembershipId equals member.Id
            join user in db.Users on member.UserId equals user.Id
            orderby m.OccurredAt descending, m.Id descending
            select new CargoMovementResponse(m.Id, p.Id, p.Name, m.Kind, m.FullDelta, m.EmptyDelta, m.FullAfter, m.EmptyAfter,
                m.Reason, member.DisplayName ?? user.Name ?? user.UserName!, m.OccurredAt, p.Kind)).ToArrayAsync(ct);
        return Results.Ok(new CargoResponse(balances.Select(b => b with {
            ReservedFull = Math.Min(b.FullQuantity, reserved.SingleOrDefault(r => r.ProductId == b.ProductId)?.Full ?? 0),
            ReservedEmpty = Math.Min(b.EmptyQuantity, reserved.SingleOrDefault(r => r.ProductId == b.ProductId)?.Empty ?? 0) }).ToArray(), movements, total, number, 20));
    }

    private static async Task<IResult> Transfer(Guid shiftId, TransferCargoRequest request, AppDbContext db, TenantContext ctx, MapPositionUpdates updates, CancellationToken ct)
    {
        request = request with { Reason = RegistrationText.Upper(request.Reason ?? "") };
        if (request.OperationId == Guid.Empty || request.ProductId == Guid.Empty || request.Kind is not ("load" or "return")
            || request.FullQuantity < 0 || request.EmptyQuantity < 0 || (request.FullQuantity == 0 && request.EmptyQuantity == 0)
            || request.Reason.Length is < 3 or > 500 || request.ExpectedCargoVersion < 0 || request.ExpectedStockVersion < 0)
            return Results.BadRequest();
        var reference = await db.OperationalShifts.AsNoTracking().SingleOrDefaultAsync(s => s.Id == shiftId, ct);
        if (reference is null || !ctx.CanAccessUnit(reference.UnitId)) return Results.NotFound();
        // Same unit lock as inventory counts/entries/returns. Acquire it before the shift lock everywhere.
        var unit = await db.Units.FromSqlInterpolated($"SELECT * FROM units WHERE id = {reference.UnitId} FOR UPDATE").SingleAsync(ct);
        var shift = await db.OperationalShifts.FromSqlInterpolated($"SELECT * FROM operational_shifts WHERE id = {shiftId} FOR UPDATE").SingleAsync(ct);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { shiftId, request }))));
        var previous = await db.ShiftCargoMovements.AsNoTracking().SingleOrDefaultAsync(m => m.Id == request.OperationId, ct);
        if (previous is not null)
            return previous.RequestHash == hash ? Results.Ok(new { id = previous.Id }) : Conflict("cargo_operation_conflict");
        if (shift.Status == "closed" || (request.Kind == "load" && shift.Status != "open")) return Conflict("cargo_shift_unavailable");
        // Inactive registrations still allow recovery of cargo already in circulation.
        var product = await db.Products.SingleOrDefaultAsync(p => p.Id == request.ProductId, ct);
        if (product is null) return Results.NotFound();
        if (product.Kind == "standard" && request.EmptyQuantity != 0) return Results.Problem(statusCode: 400, title: "Produtos comuns não possuem recipientes vazios.");
        if (request.Kind == "load" && (!unit.IsActive || !product.IsActive)) return Conflict("cargo_registration_inactive");
        if (await db.UnitStockMovements.AnyAsync(m => m.Id == request.OperationId, ct)) return Conflict("cargo_operation_conflict");
        var cargo = await db.ShiftCargoBalances.SingleOrDefaultAsync(b => b.ShiftId == shiftId && b.ProductId == request.ProductId, ct);
        var stock = await db.UnitStockBalances.SingleOrDefaultAsync(b => b.UnitId == unit.Id && b.ProductId == request.ProductId, ct);
        if ((cargo?.Version ?? 0) != request.ExpectedCargoVersion || (stock?.Version ?? 0) != request.ExpectedStockVersion)
            return Conflict("cargo_version_conflict");
        var sign = request.Kind == "load" ? 1 : -1;
        var fullDelta = sign * request.FullQuantity; var emptyDelta = sign * request.EmptyQuantity;
        var cargoFull = (long)(cargo?.FullQuantity ?? 0) + fullDelta; var cargoEmpty = (long)(cargo?.EmptyQuantity ?? 0) + emptyDelta;
        var stockFull = (long)(stock?.FullQuantity ?? 0) - fullDelta; var stockEmpty = (long)(stock?.EmptyQuantity ?? 0) - emptyDelta;
        if (cargoFull < 0 || cargoEmpty < 0 || stockFull < 0 || stockEmpty < 0) return Conflict("cargo_insufficient");
        var reserved = (await OrderAssignmentEndpoints.Reservations(db, [shiftId], ct)).SingleOrDefault(r => r.ProductId == request.ProductId);
        if (cargoFull < Math.Min(cargo?.FullQuantity ?? 0, reserved?.Full ?? 0)
            || cargoEmpty < Math.Min(cargo?.EmptyQuantity ?? 0, reserved?.Empty ?? 0)) return Conflict("cargo_reserved");
        if (cargoFull > int.MaxValue || cargoEmpty > int.MaxValue || stockFull > int.MaxValue || stockEmpty > int.MaxValue)
            return Results.BadRequest();
        var tenantId = ctx.TenantId!.Value;
        if (cargo is null) { cargo = new ShiftCargoBalance { TenantId = tenantId, ShiftId = shiftId, UnitId = unit.Id, ProductId = product.Id }; db.ShiftCargoBalances.Add(cargo); }
        if (stock is null) { stock = new UnitStockBalance { TenantId = tenantId, UnitId = unit.Id, ProductId = product.Id }; db.UnitStockBalances.Add(stock); }
        cargo.FullQuantity = (int)cargoFull; cargo.EmptyQuantity = (int)cargoEmpty; cargo.Version++;
        stock.FullQuantity = (int)stockFull; stock.EmptyQuantity = (int)stockEmpty; stock.Version++;
        // Version also invalidates a central closing confirmation opened before this transfer.
        shift.Version++;
        var movement = new ShiftCargoMovement { TenantId = tenantId, Id = request.OperationId, ShiftId = shiftId, UnitId = unit.Id,
            ProductId = product.Id, Kind = request.Kind, FullDelta = fullDelta, EmptyDelta = emptyDelta,
            FullAfter = cargo.FullQuantity, EmptyAfter = cargo.EmptyQuantity, Reason = request.Reason, RequestHash = hash,
            ActorMembershipId = ctx.MembershipId!.Value, StockMovementId = request.OperationId };
        db.ShiftCargoMovements.Add(movement);
        var stockReason = $"{(request.Kind == "load" ? "CARGA" : "DEVOLUÇÃO")} DO TURNO {shift.Id}: {request.Reason}";
        db.UnitStockMovements.Add(new UnitStockMovement { TenantId = tenantId, Id = request.OperationId, UnitId = unit.Id, ProductId = product.Id,
            Kind = request.Kind == "load" ? "exit" : "entry", FullDelta = -fullDelta, EmptyDelta = -emptyDelta,
            FullAfter = stock.FullQuantity, EmptyAfter = stock.EmptyQuantity,
            Reason = stockReason[..Math.Min(500, stockReason.Length)],
            RequestHash = hash, ActorMembershipId = ctx.MembershipId.Value, OccurredAt = movement.OccurredAt });
        db.AuditEvents.Add(new AuditEvent { TenantId = tenantId, ActorUserId = ctx.UserId!.Value, EntityId = movement.Id, Action = "cargo." + request.Kind });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict("cargo_version_conflict"); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return Conflict("cargo_operation_conflict"); }
        updates.ItineraryChanged(tenantId, shift.UnitId, shift.Id);
        return Results.Ok(new { id = movement.Id });
    }
    private static IResult Conflict(string code) => Results.Conflict(new { code });
}
