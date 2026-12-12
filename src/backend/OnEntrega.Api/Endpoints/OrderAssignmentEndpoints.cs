using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OnEntrega.Api.Tenancy;
using OnEntrega.Api.Realtime;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Domain.Access;
using OnEntrega.Domain.Orders;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Endpoints;

public static class OrderAssignmentEndpoints
{
    internal sealed record Reservation(Guid ShiftId, Guid ProductId, long Full, long Empty);
    internal static Task<Reservation[]> Reservations(AppDbContext db, Guid[] shiftIds, CancellationToken ct) =>
        (from d in db.OrderDispatches.AsNoTracking()
         join di in db.OrderDispatchItems on new { d.TenantId, d.OrderId, DispatchId = d.Id } equals new { di.TenantId, di.OrderId, di.DispatchId }
         where (d.Status == "assigned" || d.Status == "in_delivery") && shiftIds.Contains(d.ShiftId)
         group new { di.Mode, di.Quantity } by new { d.ShiftId, di.ProductId } into g
         select new Reservation(g.Key.ShiftId, g.Key.ProductId,
             g.Sum(i => i.Mode == "empty_container" ? 0L : (long)i.Quantity),
             g.Sum(i => i.Mode == "empty_container" ? (long)i.Quantity : 0L))).ToArrayAsync(ct);

    public static void MapOrderAssignmentEndpoints(this RouteGroupBuilder tenant)
    {
        tenant.MapGet("/orders/{orderId:guid}/assignment-options", Options).AddEndpointFilter(new PermissionFilter(Permissions.OrdersManage));
        tenant.MapPost("/orders/{orderId:guid}/assign", Assign).AddEndpointFilter(new PermissionFilter(Permissions.OrdersManage));
        tenant.MapPost("/orders/{orderId:guid}/unassign", Unassign).AddEndpointFilter(new PermissionFilter(Permissions.OrdersManage));
        tenant.MapGet("/shifts/{shiftId:guid}/orders", DriverOrders);
    }

    private static async Task<IResult> Options(Guid orderId, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        var order = await db.Orders.AsNoTracking().Include(o => o.Items).Include(o => o.Dispatches.Where(d => d.Status != "withdrawn")).ThenInclude(d => d.Items).AsSplitQuery().SingleOrDefaultAsync(o => o.Id == orderId, ct);
        if (order is null || !ctx.CanAccessUnit(order.UnitId)) return Results.NotFound();
        if (order.Status is not ("pending" or "assigned" or "in_delivery")) return Conflict("order_not_pending");
        var shifts = await db.OperationalShifts.AsNoTracking().Where(s => s.UnitId == order.UnitId && s.Status == "open"
            && db.Users.Any(u => u.Id == s.DriverUserId && u.IsActive)
            && db.Units.Any(u => u.Id == s.UnitId && u.IsActive)
            && db.Vehicles.Any(v => v.Id == s.VehicleId && v.UnitId == s.UnitId && v.IsActive)
            && db.Memberships.Any(m => m.Id == s.MembershipId && m.IsActive && (m.AllUnits || db.MembershipUnits.Any(mu => mu.MembershipId == m.Id && mu.UnitId == s.UnitId)))
            && (from r in db.MembershipRoles join p in db.RolePermissions on r.RoleId equals p.RoleId
                where r.MembershipId == s.MembershipId && p.Permission == Permissions.ShiftsOperate select r).Any())
            .OrderBy(s => s.DriverName).ThenBy(s => s.Id).ToArrayAsync(ct);
        var ids = shifts.Select(s => s.Id).ToArray();
        var reserved = await Reservations(db, ids, ct);
        var balances = await db.ShiftCargoBalances.AsNoTracking().Where(b => ids.Contains(b.ShiftId)).ToArrayAsync(ct);
        var vehicleIds = shifts.Select(s => s.VehicleId).Distinct().ToArray();
        var vehicleTypes = await db.Vehicles.AsNoTracking().Where(v => vehicleIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.Type, ct);
        var activeTrips = await db.OrderDispatches.AsNoTracking().Where(d => ids.Contains(d.ShiftId) && (d.Status == "assigned" || d.Status == "in_delivery"))
            .GroupBy(d => d.ShiftId).Select(g => new { ShiftId = g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.ShiftId, g => g.Count, ct);
        var readLocation = ctx.HasPermission(Permissions.ShiftsRead);
        var allocated = order.Dispatches.SelectMany(d => d.Items).GroupBy(i => i.OrderItemId).ToDictionary(g => g.Key, g => g.Sum(i => (long)(i.DeliveredQuantity ?? i.Quantity)));
        var required = order.Items.Select(i => new { i.ProductId, i.ProductName, i.Mode, Quantity = i.Quantity - allocated.GetValueOrDefault(i.Id) }).Where(i => i.Quantity > 0).GroupBy(i => i.ProductId).Select(g => new {
            ProductId = g.Key, Name = g.First().ProductName, ProductKind = g.First().Mode == "unit" ? "standard" : "container",
            Full = g.Sum(i => i.Mode == "empty_container" ? 0L : (long)i.Quantity), Empty = g.Sum(i => i.Mode == "empty_container" ? (long)i.Quantity : 0L) }).ToArray();
        return Results.Ok(shifts.Select(s => {
            var cargo = required.Select(r => {
                var b = balances.SingleOrDefault(b => b.ShiftId == s.Id && b.ProductId == r.ProductId);
                var reservedItem = reserved.SingleOrDefault(b => b.ShiftId == s.Id && b.ProductId == r.ProductId);
                return new AssignmentCargoResponse(r.ProductId, r.Name, r.Full, r.Empty, Math.Max(0, (b?.FullQuantity ?? 0) - (reservedItem?.Full ?? 0)), Math.Max(0, (b?.EmptyQuantity ?? 0) - (reservedItem?.Empty ?? 0)), r.ProductKind);
            }).ToArray();
            return new AssignmentOptionResponse(s.Id, s.DriverName, s.VehicleName, s.VehiclePlate,
                cargo.All(c => c.AvailableFull >= c.RequiredFull && c.AvailableEmpty >= c.RequiredEmpty), cargo,
                readLocation && s.Latitude.HasValue && s.LocationCapturedAt.HasValue
                    ? new(s.Latitude.Value, s.Longitude!.Value, s.LocationAccuracy, s.LocationCapturedAt.Value, s.LocationIsMocked) : null,
                activeTrips.GetValueOrDefault(s.Id), vehicleTypes[s.VehicleId], readLocation);
        }).ToArray());
    }

    internal static async Task<Order?> LockOrder(Guid id, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        var reference = await db.Orders.AsNoTracking().Where(o => o.Id == id).Select(o => new { o.UnitId }).SingleOrDefaultAsync(ct);
        if (reference is null || !ctx.CanAccessUnit(reference.UnitId)) return null;
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM orders WHERE id = {id} AND tenant_id = {ctx.TenantId!.Value} FOR UPDATE", ct);
        return await db.Orders.Include(o => o.Items).Include(o => o.Dispatches).ThenInclude(d => d.Items).AsSplitQuery().SingleAsync(o => o.Id == id, ct);
    }
    private static string Hash(object value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, new JsonSerializerOptions(JsonSerializerDefaults.Web)))));
    private static IResult Conflict(string code) => Results.Conflict(new { code });

    private static async Task<IResult> Assign(Guid orderId, AssignOrderRequest request, AppDbContext db, TenantContext ctx, MapPositionUpdates updates, CancellationToken ct)
    {
        if (request.OperationId == Guid.Empty || request.ShiftId == Guid.Empty || request.ExpectedVersion < 1) return Results.BadRequest();
        var order = await LockOrder(orderId, db, ctx, ct); if (order is null) return Results.NotFound();
        object canonical = request.Items is null ? new { request.OperationId, request.ShiftId, request.ExpectedVersion } : request;
        var hash = Hash(new { orderId, Kind = "assigned", Request = canonical });
        if (await OrderEndpoints.Replay(request.OperationId, orderId, hash, db, ct) is { } replay) return replay;
        if (order.Version != request.ExpectedVersion) return Conflict("order_version_conflict");
        if (order.Status is not ("pending" or "assigned" or "in_delivery")) return Conflict("order_not_pending");
        var allocated = order.Dispatches.Where(d => d.Status != "withdrawn").SelectMany(d => d.Items).GroupBy(i => i.OrderItemId)
            .ToDictionary(g => g.Key, g => (Quantity: g.Sum(i => (long)(i.DeliveredQuantity ?? i.Quantity)), Deferred: g.Sum(i => i.Mode != "exchange" ? 0L : (long)(i.DeliveredQuantity.HasValue ? i.DeliveredQuantity.Value - i.CollectedQuantity!.Value : i.DeferredContainerQuantity))));
        var remaining = order.Items.ToDictionary(i => i.Id, i => i.Quantity - allocated.GetValueOrDefault(i.Id).Quantity);
        var items = request.Items ?? order.Items.Where(i => remaining[i.Id] > 0).Select(i => new AssignOrderItemRequest(i.Id, (int)remaining[i.Id])).ToArray();
        if (items.Length == 0) return Conflict("order_fully_assigned");
        if (items.Length > 50 || items.Any(i => i is null || i.Quantity <= 0 || !remaining.ContainsKey(i.OrderItemId) || i.Quantity > remaining[i.OrderItemId])
            || items.Select(i => i.OrderItemId).Distinct().Count() != items.Length) return Results.BadRequest(new { code = "assignment_quantities_invalid" });
        // Shared lock order: order -> unit -> shift -> membership. Cargo transfers also lock unit -> shift.
        var unit = await db.Units.FromSqlInterpolated($"SELECT * FROM units WHERE id = {order.UnitId} FOR UPDATE").SingleAsync(ct);
        if (!unit.IsActive) return Conflict("order_unit_inactive");
        var shift = await db.OperationalShifts.FromSqlInterpolated($"SELECT * FROM operational_shifts WHERE id = {request.ShiftId} FOR UPDATE").SingleOrDefaultAsync(ct);
        if (shift is null || shift.UnitId != order.UnitId) return Results.NotFound();
        if (shift.Status != "open" || !await db.Users.AnyAsync(u => u.Id == shift.DriverUserId && u.IsActive, ct)
            || !await db.Vehicles.AnyAsync(v => v.Id == shift.VehicleId && v.IsActive && v.UnitId == shift.UnitId, ct)) return Conflict("assignment_shift_unavailable");
        var member = await db.Memberships.FromSqlInterpolated($"SELECT * FROM tenant_memberships WHERE id = {shift.MembershipId} FOR SHARE").SingleAsync(ct);
        if (!member.IsActive || (!member.AllUnits && !await db.MembershipUnits.AnyAsync(m => m.MembershipId == member.Id && m.UnitId == shift.UnitId, ct))
            || !await (from r in db.MembershipRoles join p in db.RolePermissions on r.RoleId equals p.RoleId
                where r.MembershipId == member.Id && p.Permission == Permissions.ShiftsOperate select r).AnyAsync(ct)) return Conflict("assignment_shift_unavailable");
        var now = new DateTimeOffset(DateTime.UtcNow.Ticks / 10 * 10, TimeSpan.Zero);
        var lastNumber = order.Dispatches.Select(d => d.Number).DefaultIfEmpty().Max();
        if (lastNumber == int.MaxValue) return Conflict("order_fully_assigned");
        var dispatch = new OrderDispatch { TenantId = order.TenantId, Id = request.OperationId, OrderId = order.Id, UnitId = order.UnitId,
            Number = lastNumber + 1, ShiftId = shift.Id, ActorMembershipId = ctx.MembershipId!.Value, DriverName = shift.DriverName,
            VehicleName = shift.VehicleName, VehiclePlate = shift.VehiclePlate, AssignedAt = now };
        foreach (var item in items)
        {
            var original = order.Items.Single(i => i.Id == item.OrderItemId);
            var used = allocated.GetValueOrDefault(original.Id);
            var collectRemaining = Math.Max(0, original.Quantity - original.DeferredContainerQuantity - (used.Quantity - used.Deferred));
            dispatch.Items.Add(new OrderDispatchItem { TenantId = order.TenantId, OrderId = order.Id, DispatchId = dispatch.Id,
                OrderItemId = item.OrderItemId, Quantity = item.Quantity,
                ProductId = original.ProductId, ProductName = original.ProductName, ProductCode = original.ProductCode,
                ProductVersion = original.ProductVersion, Mode = original.Mode, UnitPrice = original.UnitPrice, Position = original.Position,
                DeferredContainerQuantity = original.Mode == "exchange" ? (int)Math.Max(0, item.Quantity - collectRemaining) : 0 });
        }
        order.Dispatches.Add(dispatch); db.OrderDispatches.Add(dispatch);
        SyncAssignment(order); order.UpdatedAt = now; order.Version++;
        shift.Version++;
        if (await OrderEndpoints.Save(order, request.OperationId, "assigned", hash, db, ctx, ct) is { } error) return error;
        updates.NotifyDriver(new(request.OperationId, order.TenantId, order.UnitId, shift.Id, shift.DriverUserId,
            "assigned", order.Id, order.Number, dispatch.Id, DateTimeOffset.UtcNow));
        updates.ItineraryChanged(order.TenantId, order.UnitId, shift.Id);
        return Results.Ok(await OrderEndpoints.CurrentResponse(order, db, ct));
    }

    private static async Task<IResult> Unassign(Guid orderId, UnassignOrderRequest request, AppDbContext db, TenantContext ctx, MapPositionUpdates updates, CancellationToken ct)
    {
        request = request with { Reason = RegistrationText.Upper(request.Reason ?? "") };
        if (request.OperationId == Guid.Empty || request.ExpectedVersion < 1 || request.Reason.Length is < 3 or > 500) return Results.BadRequest();
        var order = await LockOrder(orderId, db, ctx, ct); if (order is null) return Results.NotFound();
        object canonical = request.DispatchId is null ? new { request.OperationId, request.ExpectedVersion, request.Reason } : request;
        var hash = Hash(new { orderId, Kind = "unassigned", Request = canonical });
        if (await OrderEndpoints.Replay(request.OperationId, orderId, hash, db, ct) is { } replay) return replay;
        if (order.Version != request.ExpectedVersion) return Conflict("order_version_conflict");
        if (order.Status is not ("assigned" or "in_delivery")) return Conflict("order_not_assigned");
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM units WHERE id = {order.UnitId} FOR UPDATE", ct);
        var targets = order.Dispatches.Where(d => d.Status == "assigned" && (!request.DispatchId.HasValue || d.Id == request.DispatchId)).ToArray();
        if (targets.Length == 0) return Results.NotFound();
        foreach (var shiftId in targets.Select(d => d.ShiftId).Distinct().Order())
        {
            var shift = await db.OperationalShifts.FromSqlInterpolated($"SELECT * FROM operational_shifts WHERE id = {shiftId} FOR UPDATE").SingleAsync(ct);
            shift.Version++;
            updates.NotifyDriver(new(request.OperationId, order.TenantId, order.UnitId, shift.Id, shift.DriverUserId,
                "withdrawn", order.Id, order.Number, targets.Count(d => d.ShiftId == shift.Id) == 1
                    ? targets.Single(d => d.ShiftId == shift.Id).Id : null, DateTimeOffset.UtcNow));
        }
        order.UpdatedAt = new(DateTime.UtcNow.Ticks / 10 * 10, TimeSpan.Zero); order.Version++;
        foreach (var dispatch in targets) { dispatch.Status = "withdrawn"; dispatch.WithdrawnAt = order.UpdatedAt; dispatch.WithdrawalReason = request.Reason; dispatch.Version++; }
        SyncAssignment(order);
        if (await OrderEndpoints.Save(order, request.OperationId, "unassigned", hash, db, ctx, ct, request.Reason) is { } error) return error;
        foreach (var target in targets) updates.ItineraryChanged(order.TenantId, order.UnitId, target.ShiftId);
        return Results.Ok(await OrderEndpoints.CurrentResponse(order, db, ct));
    }

    internal static void SyncAssignment(Order order)
    {
        var active = order.Dispatches.Where(d => d.Status != "withdrawn").ToArray();
        var first = active.OrderBy(d => d.Status == "delivered").ThenBy(d => d.Number).FirstOrDefault();
        var delivered = active.SelectMany(d => d.Items).Sum(i => (long)(i.DeliveredQuantity ?? 0));
        order.Status = delivered == order.Items.Sum(i => (long)i.Quantity) ? "delivered" : active.Any(d => d.Status == "in_delivery") || delivered > 0 ? "in_delivery" : first is null ? "pending" : "assigned";
        order.DeliveredAt = order.Status == "delivered" ? order.UpdatedAt : null;
        order.AssignedShiftId = first?.ShiftId; order.AssignedByMembershipId = first?.ActorMembershipId; order.AssignedAt = first?.AssignedAt;
        order.AssignedDriverName = first?.DriverName; order.AssignedVehicleName = first?.VehicleName; order.AssignedVehiclePlate = first?.VehiclePlate;
    }

    private static async Task<IResult> DriverOrders(Guid shiftId, int? page, string? status, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        var central = ctx.HasPermission(Permissions.OrdersRead);
        if (!central && !ctx.HasPermission(Permissions.ShiftsOperate)) return Results.Forbid();
        var shift = await db.OperationalShifts.AsNoTracking().SingleOrDefaultAsync(s => s.Id == shiftId && (central || s.DriverUserId == ctx.UserId), ct);
        if (shift is null || !ctx.CanAccessUnit(shift.UnitId)) return Results.NotFound();
        var number = page ?? 1; if (number < 1 || number > int.MaxValue / 20) return Results.BadRequest();
        if (status is not (null or "all" or "active" or "assigned" or "in_delivery" or "delivered")) return Results.BadRequest();
        // Include the known unit to use the tenant/unit/shift index for completed history too.
        var query = db.OrderDispatches.AsNoTracking().Where(d => d.UnitId == shift.UnitId && d.ShiftId == shiftId && d.Status != "withdrawn");
        if (status == "active") query = query.Where(d => d.Status == "assigned" || d.Status == "in_delivery");
        else if (status is "assigned" or "in_delivery" or "delivered") query = query.Where(d => d.Status == status);
        var total = await query.CountAsync(ct);
        var sorted = status == "delivered" ? query.OrderByDescending(d => d.DeliveredAt).ThenByDescending(d => d.Id)
            : query.OrderBy(d => d.Status == "delivered").ThenBy(d => d.AssignedAt).ThenBy(d => d.Id);
        var dispatches = await sorted.Skip((number - 1) * 20).Take(20).Include(d => d.Items).ToArrayAsync(ct);
        var ids = dispatches.Select(d => d.OrderId).Distinct().ToArray();
        var orders = await db.Orders.AsNoTracking().Where(o => ids.Contains(o.Id)).Include(o => o.Items).ToDictionaryAsync(o => o.Id, ct);
        var progress = await OrderEndpoints.DeliveryProgress(db, orders.Values.ToArray(), ct);
        var pending = await OrderCargoAvailability.Pending(db, ids, ct);
        var customerIds = orders.Values.Select(o => o.CustomerId).Distinct().ToArray();
        var productIds = dispatches.SelectMany(d => d.Items).Select(i => i.ProductId).Distinct().ToArray();
        var returns = await db.ContainerDebts.AsNoTracking().Where(d => d.UnitId == shift.UnitId && customerIds.Contains(d.CustomerId)
                && productIds.Contains(d.ProductId) && d.ReturnedQuantity < d.Quantity)
            .GroupBy(d => new { d.CustomerId, d.ProductId })
            .Select(g => new { g.Key.CustomerId, g.Key.ProductId, Quantity = g.Sum(d => (long)d.Quantity - d.ReturnedQuantity) }).ToArrayAsync(ct);
        var received = await DeliveryContainerReturns.Received(db, dispatches.Select(d => d.Id).ToArray(), ct);
        return Results.Ok(new AssignedOrderPage(dispatches.Select(d => {
            var response = OrderEndpoints.Response(orders[d.OrderId], pending, [d], progress[d.OrderId]);
            return response with { Items = response.Dispatches![0].Items, UnassignedItems = [], DispatchId = d.Id, DispatchNumber = d.Number,
                ContainerReturnBalances = returns.Where(r => r.CustomerId == orders[d.OrderId].CustomerId && d.Items.Any(i => i.ProductId == r.ProductId))
                    .Select(r => new ContainerReturnBalanceResponse(r.ProductId, r.Quantity)).ToArray(),
                Dispatches = response.Dispatches.Select(r => r with { ContainerReturns = received.GetValueOrDefault(r.Id) ?? [] }).ToArray() };
        }).ToArray(), total, number, 20));
    }
}
