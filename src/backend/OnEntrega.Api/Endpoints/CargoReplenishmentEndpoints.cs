using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OnEntrega.Api.Realtime;
using OnEntrega.Api.Tenancy;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Domain.Access;
using OnEntrega.Domain.Operations;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Endpoints;

public static class CargoReplenishmentEndpoints
{
    public static void MapCargoReplenishmentEndpoints(this RouteGroupBuilder tenant) =>
        tenant.MapPost("/shifts/{shiftId:guid}/cargo/replenishments", Replenish)
            .AddEndpointFilter(new PermissionFilter(Permissions.InventoryManage));

    private static IResult Conflict(string code) => Results.Conflict(new { code });

    private static async Task<IResult> Replenish(Guid shiftId, ReplenishCargoRequest request,
        AppDbContext db, TenantContext ctx, MapPositionUpdates updates, CancellationToken ct)
    {
        request = request with { Reason = RegistrationText.Upper(request.Reason ?? "") };
        if (request.OperationId == Guid.Empty || request.ToShiftId == Guid.Empty || request.ToShiftId == shiftId || request.ProductId == Guid.Empty
            || request.FullQuantity < 0 || request.EmptyQuantity < 0 || (request.FullQuantity == 0 && request.EmptyQuantity == 0)
            || request.ExpectedFromVersion < 0 || request.ExpectedToVersion < 0 || request.Reason.Length is < 3 or > 500)
            return Results.BadRequest();
        var ids = new[] { shiftId, request.ToShiftId };
        var references = await db.OperationalShifts.AsNoTracking().Where(s => ids.Contains(s.Id)).ToArrayAsync(ct);
        if (references.Length != 2 || references.Any(s => !ctx.CanAccessUnit(s.UnitId)) || references[0].UnitId != references[1].UnitId)
            return Results.NotFound();
        var unitId = references[0].UnitId;
        var unit = await db.Units.FromSqlInterpolated($"SELECT * FROM units WHERE id = {unitId} FOR UPDATE").SingleAsync(ct);
        var shifts = new List<OperationalShift>();
        foreach (var id in ids.Order())
            shifts.Add(await db.OperationalShifts.FromSqlInterpolated($"SELECT * FROM operational_shifts WHERE id = {id} FOR UPDATE").SingleAsync(ct));
        var source = shifts.Single(s => s.Id == shiftId); var destination = shifts.Single(s => s.Id == request.ToShiftId);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { shiftId, request, actor = ctx.MembershipId }))));
        var replay = await db.ShiftCargoTransfers.AsNoTracking().SingleOrDefaultAsync(t => t.Id == request.OperationId, ct);
        if (replay is not null) return replay.RequestHash == hash ? Results.Ok(new { id = replay.Id }) : Conflict("cargo_operation_conflict");
        if (source.Status == "closed" || destination.Status != "open") return Conflict("cargo_shift_unavailable");
        var product = await db.Products.SingleOrDefaultAsync(p => p.Id == request.ProductId, ct);
        if (!unit.IsActive || product?.IsActive != true) return Conflict("cargo_registration_inactive");
        if (product.Kind == "standard" && request.EmptyQuantity != 0) return Results.Problem(statusCode: 400, title: "Produtos comuns não possuem recipientes vazios.");
        var member = await db.Memberships.FromSqlInterpolated($"SELECT * FROM tenant_memberships WHERE id = {destination.MembershipId} FOR SHARE").SingleAsync(ct);
        if (!member.IsActive || (!member.AllUnits && !await db.MembershipUnits.AnyAsync(m => m.MembershipId == member.Id && m.UnitId == unitId, ct))
            || !await db.Vehicles.AnyAsync(v => v.Id == destination.VehicleId && v.UnitId == unitId && v.IsActive, ct)
            || !await (from r in db.MembershipRoles join p in db.RolePermissions on r.RoleId equals p.RoleId
                where r.MembershipId == member.Id && p.Permission == Permissions.ShiftsOperate select r).AnyAsync(ct)) return Conflict("cargo_shift_unavailable");
        var balances = await db.ShiftCargoBalances.Where(b => ids.Contains(b.ShiftId) && b.ProductId == request.ProductId).ToArrayAsync(ct);
        var from = balances.SingleOrDefault(b => b.ShiftId == source.Id);
        var to = balances.SingleOrDefault(b => b.ShiftId == destination.Id);
        if ((from?.Version ?? 0) != request.ExpectedFromVersion || (to?.Version ?? 0) != request.ExpectedToVersion)
            return Conflict("cargo_version_conflict");
        var fromFull = (long)(from?.FullQuantity ?? 0) - request.FullQuantity;
        var fromEmpty = (long)(from?.EmptyQuantity ?? 0) + request.EmptyQuantity;
        var toFull = (long)(to?.FullQuantity ?? 0) + request.FullQuantity;
        var toEmpty = (long)(to?.EmptyQuantity ?? 0) - request.EmptyQuantity;
        if (fromFull < 0 || toEmpty < 0) return Conflict("cargo_insufficient");
        if (fromEmpty > int.MaxValue || toFull > int.MaxValue) return Results.BadRequest();
        var reservations = await OrderAssignmentEndpoints.Reservations(db, ids, ct);
        var fromReserved = reservations.SingleOrDefault(r => r.ShiftId == source.Id && r.ProductId == request.ProductId);
        var toReserved = reservations.SingleOrDefault(r => r.ShiftId == destination.Id && r.ProductId == request.ProductId);
        if (fromFull < Math.Min(from?.FullQuantity ?? 0, fromReserved?.Full ?? 0)
            || toEmpty < Math.Min(to?.EmptyQuantity ?? 0, toReserved?.Empty ?? 0)) return Conflict("cargo_reserved");
        var tenantId = ctx.TenantId!.Value;
        if (from is null) { from = new() { TenantId = tenantId, UnitId = unitId, ShiftId = source.Id, ProductId = request.ProductId }; db.ShiftCargoBalances.Add(from); }
        if (to is null) { to = new() { TenantId = tenantId, UnitId = unitId, ShiftId = destination.Id, ProductId = request.ProductId }; db.ShiftCargoBalances.Add(to); }
        from.FullQuantity = (int)fromFull; from.EmptyQuantity = (int)fromEmpty; from.Version++;
        to.FullQuantity = (int)toFull; to.EmptyQuantity = (int)toEmpty; to.Version++;
        source.Version++; destination.Version++;
        var transfer = new ShiftCargoTransfer { TenantId = tenantId, Id = request.OperationId, UnitId = unitId, ProductId = request.ProductId,
            FromShiftId = source.Id, ToShiftId = destination.Id, FullQuantity = request.FullQuantity, EmptyQuantity = request.EmptyQuantity,
            Reason = request.Reason, RequestHash = hash, ActorMembershipId = ctx.MembershipId!.Value };
        db.ShiftCargoTransfers.Add(transfer);
        var description = $"{source.DriverName} · {source.VehiclePlate} → {destination.DriverName} · {destination.VehiclePlate}: {request.Reason}";
        foreach (var (shift, counterpart, full, empty, balance) in new[] {
            (source, destination, -request.FullQuantity, request.EmptyQuantity, from),
            (destination, source, request.FullQuantity, -request.EmptyQuantity, to) })
            db.ShiftCargoMovements.Add(new() { TenantId = tenantId, Id = Guid.NewGuid(), UnitId = unitId, ShiftId = shift.Id, ProductId = request.ProductId,
                Kind = "transfer", TransferId = transfer.Id, CounterpartShiftId = counterpart.Id, FullDelta = full, EmptyDelta = empty,
                FullAfter = balance.FullQuantity, EmptyAfter = balance.EmptyQuantity, Reason = description[..Math.Min(500, description.Length)],
                RequestHash = hash, ActorMembershipId = ctx.MembershipId.Value, OccurredAt = transfer.OccurredAt });
        db.AuditEvents.Add(new() { TenantId = tenantId, ActorUserId = ctx.UserId!.Value, EntityId = transfer.Id, Action = "cargo.replenished" });
        await db.SaveChangesAsync(ct);
        foreach (var shift in shifts) updates.ItineraryChanged(tenantId, unitId, shift.Id);
        return Results.Ok(new { id = transfer.Id });
    }
}
