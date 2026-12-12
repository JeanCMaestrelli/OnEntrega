using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnEntrega.Api.Tenancy;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Domain.Access;
using OnEntrega.Domain.Operations;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Endpoints;

public static class ShiftEndpoints
{
    public static void MapShiftEndpoints(this RouteGroupBuilder tenant)
    {
        tenant.MapCargoEndpoints();
        tenant.MapGet("/shifts", List).AddEndpointFilter(new PermissionFilter(Permissions.ShiftsRead));
        tenant.MapGet("/shifts/mine", Mine).AddEndpointFilter(new PermissionFilter(Permissions.ShiftsOperate));
        tenant.MapGet("/shifts/vehicles", Vehicles).AddEndpointFilter(new PermissionFilter(Permissions.ShiftsOperate));
        tenant.MapPost("/shifts", Open).AddEndpointFilter(new PermissionFilter(Permissions.ShiftsOperate));
        tenant.MapPost("/shifts/{shiftId:guid}/close-requests", RequestClose);
        tenant.MapPost("/shifts/{shiftId:guid}/confirm-close", ConfirmClose).AddEndpointFilter(new PermissionFilter(Permissions.ShiftsManage));
    }

    // This discovery route returns only the caller's active reference, never another tenant's operational details.
    public static async Task<IResult> ActiveReference(HttpContext http, AppDbContext db, CancellationToken ct)
    {
        var userId = Guid.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        await using var tx = await TenantTransaction.BeginAsync(db, userId, ct);
        var active = await db.OperationalShifts.IgnoreQueryFilters().AsNoTracking()
            .Where(s => s.DriverUserId == userId && s.Status != "closed")
            .Select(s => new ActiveShiftReference(s.Id, s.TenantId, s.UnitId)).SingleOrDefaultAsync(ct);
        await tx.CommitAsync(ct);
        return active is null ? Results.NoContent() : Results.Ok(active);
    }

    private static IQueryable<OperationalShift> Accessible(AppDbContext db, TenantContext ctx)
    {
        var ids = ctx.UnitIds.ToArray();
        return db.OperationalShifts.Where(s => ctx.AllUnits || ids.Contains(s.UnitId));
    }

    private static IQueryable<ShiftResponse> Responses(IQueryable<OperationalShift> query, AppDbContext db) =>
        from s in query join unit in db.Units on s.UnitId equals unit.Id
        join vehicle in db.Vehicles on new { s.TenantId, s.VehicleId } equals new { vehicle.TenantId, VehicleId = vehicle.Id }
        select new ShiftResponse(s.Id, s.UnitId, unit.Name, s.VehicleId, s.VehicleName, s.VehiclePlate,
            s.DriverName, s.Status, s.OpenedAt, s.CloseRequestedAt, s.ClosedAt, s.ClosingNote, s.Version, vehicle.Type,
            unit.Latitude.HasValue ? new MapPoint(unit.Latitude.Value, unit.Longitude!.Value) : null);

    private static async Task<IResult> List(Guid unitId, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        if (!ctx.CanAccessUnit(unitId)) return Results.NotFound();
        var rows = Accessible(db, ctx).AsNoTracking().Where(s => s.UnitId == unitId)
            .OrderBy(s => s.Status == "closed").ThenByDescending(s => s.OpenedAt).ThenByDescending(s => s.Id).Take(100);
        return Results.Ok(await Responses(rows, db).ToArrayAsync(ct));
    }

    private static async Task<IResult> Mine(AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        var shift = await Responses(Accessible(db, ctx).AsNoTracking()
            .Where(s => s.DriverUserId == ctx.UserId && s.Status != "closed"), db).SingleOrDefaultAsync(ct);
        return shift is null ? Results.NoContent() : Results.Ok(shift);
    }

    private static async Task<IResult> Vehicles(Guid unitId, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        if (!ctx.CanAccessUnit(unitId)) return Results.NotFound();
        return Results.Ok(await db.Vehicles.AsNoTracking()
            .Where(v => v.UnitId == unitId && v.IsActive && db.Units.Any(u => u.Id == unitId && u.IsActive)
                && !db.OperationalShifts.Any(s => s.VehicleId == v.Id && s.Status != "closed"))
            .OrderBy(v => v.Name).ThenBy(v => v.Plate)
            .Select(v => new ShiftVehicleResponse(v.Id, v.Name, v.Plate, v.Type)).ToArrayAsync(ct));
    }

    private static async Task<IResult> Open(OpenShiftRequest request, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        if (request.OperationId == Guid.Empty || request.UnitId == Guid.Empty || request.VehicleId == Guid.Empty)
            return Results.BadRequest();
        if (!ctx.CanAccessUnit(request.UnitId)) return Results.NotFound();
        var replay = await db.OperationalShifts.AsNoTracking().SingleOrDefaultAsync(s => s.Id == request.OperationId, ct);
        if (replay is not null)
            return replay.DriverUserId == ctx.UserId && replay.UnitId == request.UnitId && replay.VehicleId == request.VehicleId
                ? await Response(replay.Id, db, ct) : Conflict("shift_operation_conflict");

        // Locks also serialize opening against changes to the branch/vehicle registration.
        var unit = await db.Units.FromSqlInterpolated($"SELECT * FROM units WHERE id = {request.UnitId} FOR SHARE").SingleOrDefaultAsync(ct);
        if (unit is not { IsActive: true }) return Conflict("shift_unit_unavailable");
        var vehicle = await db.Vehicles.FromSqlInterpolated($"SELECT * FROM vehicles WHERE id = {request.VehicleId} FOR UPDATE").SingleOrDefaultAsync(ct);
        if (vehicle is null || vehicle.UnitId != request.UnitId) return Results.NotFound();
        if (!vehicle.IsActive) return Conflict("shift_vehicle_unavailable");
        var member = await db.Memberships.FromSqlInterpolated($"SELECT * FROM tenant_memberships WHERE id = {ctx.MembershipId!.Value} FOR SHARE").SingleAsync(ct);
        if (!member.IsActive) return Results.NotFound();
        if (!member.AllUnits && !await db.MembershipUnits.AnyAsync(m => m.MembershipId == member.Id && m.UnitId == request.UnitId, ct))
            return Results.NotFound();
        if (!await (from role in db.MembershipRoles join permission in db.RolePermissions on role.RoleId equals permission.RoleId
                    where role.MembershipId == member.Id && permission.Permission == Permissions.ShiftsOperate select permission).AnyAsync(ct))
            return Results.Forbid();
        var name = member.DisplayName ?? await db.Users.Where(u => u.Id == ctx.UserId).Select(u => u.Name).SingleAsync(ct) ?? "ENTREGADOR";
        var shift = new OperationalShift {
            TenantId = ctx.TenantId!.Value, Id = request.OperationId, UnitId = unit.Id, VehicleId = vehicle.Id,
            MembershipId = member.Id, DriverUserId = ctx.UserId!.Value, DriverName = name,
            VehicleName = vehicle.Name, VehiclePlate = vehicle.Plate,
        };
        db.OperationalShifts.Add(shift);
        Audit(db, ctx, shift, "shift.opened");
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Includes a conflicting driver in another company. Never include its name, IDs or data.
            return Conflict("shift_unavailable");
        }
        return await Response(shift.Id, db, ct);
    }

    private static async Task<IResult> RequestClose(Guid shiftId, RequestShiftCloseRequest request, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        var manage = ctx.HasPermission(Permissions.ShiftsManage);
        if (!manage && !ctx.HasPermission(Permissions.ShiftsOperate)) return Results.Forbid();
        var shift = await db.OperationalShifts.FromSqlInterpolated($"SELECT * FROM operational_shifts WHERE id = {shiftId} FOR UPDATE")
            .SingleOrDefaultAsync(s => manage || s.DriverUserId == ctx.UserId, ct);
        if (shift is not null && !ctx.CanAccessUnit(shift.UnitId)) return Results.NotFound();
        if (shift is null) return Results.NotFound();
        if (shift.Status != "open") return await Response(shift.Id, db, ct); // Safe retry after a lost response.
        if (request.ExpectedVersion != shift.Version) return Conflict("shift_version_conflict");
        shift.Status = "closing"; shift.CloseRequestedAt = DateTimeOffset.UtcNow; shift.Version++;
        Audit(db, ctx, shift, "shift.close_requested");
        return await Save(shift.Id, db, ct);
    }

    private static async Task<IResult> ConfirmClose(Guid shiftId, ConfirmShiftCloseRequest request, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        if (!request.ReconciliationConfirmed || request.Note?.Length > 500) return Results.BadRequest();
        var shift = await db.OperationalShifts.FromSqlInterpolated($"SELECT * FROM operational_shifts WHERE id = {shiftId} FOR UPDATE").SingleOrDefaultAsync(ct);
        if (shift is not null && !ctx.CanAccessUnit(shift.UnitId)) return Results.NotFound();
        if (shift is null) return Results.NotFound();
        if (shift.Status == "closed") return await Response(shift.Id, db, ct);
        if (shift.Status != "closing") return Conflict("shift_close_not_requested");
        if (request.ExpectedVersion != shift.Version) return Conflict("shift_version_conflict");
        if (await db.OrderDispatches.AnyAsync(d => d.ShiftId == shiftId && (d.Status == "assigned" || d.Status == "in_delivery"), ct)) return Conflict("shift_orders_pending");
        if (await db.ShiftCargoBalances.AnyAsync(b => b.ShiftId == shiftId && (b.FullQuantity > 0 || b.EmptyQuantity > 0), ct))
            return Conflict("shift_cargo_pending");
        // The delivery module must add its offline-pending reconciliation gate before offline completion is enabled.
        shift.Status = "closed"; shift.ClosedAt = DateTimeOffset.UtcNow;
        shift.ClosedByMembershipId = ctx.MembershipId; shift.ClosingNote = request.Note?.Trim(); shift.Version++;
        Audit(db, ctx, shift, "shift.closed");
        return await Save(shift.Id, db, ct);
    }

    private static async Task<IResult> Save(Guid id, AppDbContext db, CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict("shift_version_conflict"); }
        return await Response(id, db, ct);
    }
    private static async Task<IResult> Response(Guid id, AppDbContext db, CancellationToken ct) =>
        Results.Ok(await Responses(db.OperationalShifts.AsNoTracking().Where(s => s.Id == id), db).SingleAsync(ct));
    private static IResult Conflict(string code) => Results.Conflict(new { code });
    private static void Audit(AppDbContext db, TenantContext ctx, OperationalShift shift, string action) =>
        db.AuditEvents.Add(new AuditEvent { TenantId = shift.TenantId, ActorUserId = ctx.UserId!.Value, EntityId = shift.Id, Action = action });
}
