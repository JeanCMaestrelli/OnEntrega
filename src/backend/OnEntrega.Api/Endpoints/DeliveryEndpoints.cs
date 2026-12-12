using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OnEntrega.Api.Tenancy;
using OnEntrega.Api.Realtime;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Domain.Access;
using OnEntrega.Domain.Customers;
using OnEntrega.Domain.Operations;
using OnEntrega.Domain.Orders;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Endpoints;

public static class DeliveryEndpoints
{
    public static void MapDeliveryEndpoints(this RouteGroupBuilder tenant)
    {
        tenant.MapPost("/orders/{orderId:guid}/dispatches/{dispatchId:guid}/start", Start)
            .AddEndpointFilter(new PermissionFilter(Permissions.ShiftsOperate));
        tenant.MapPost("/orders/{orderId:guid}/dispatches/{dispatchId:guid}/complete", Complete)
            .AddEndpointFilter(new PermissionFilter(Permissions.ShiftsOperate));
    }
    private static IResult Conflict(string code) => Results.Conflict(new { code });
    private static DateTimeOffset Now() => new(DateTime.UtcNow.Ticks / 10 * 10, TimeSpan.Zero);
    private static string Hash(Guid dispatchId, string kind, object request, Guid actor) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { dispatchId, kind, request, actor }))));
    private static async Task<DeliveryReceiptResponse> Receipt(OrderDispatch d, Guid operationId, AppDbContext db, CancellationToken ct)
    {
        // A partial confirmation creates the next physical trip under this stable operation ID.
        // Replay returns only this driver's continuation, never another driver's allocation.
        var next = await db.OrderDispatches.AsNoTracking().Include(n => n.Items)
            .SingleOrDefaultAsync(n => n.Id == operationId && n.OrderId == d.OrderId && n.ShiftId == d.ShiftId && n.Status != "withdrawn", ct);
        OrderDispatchResponse? continuation = null;
        var order = await db.Orders.AsNoTracking().Include(o => o.Items).SingleAsync(o => o.Id == d.OrderId, ct);
        var progress = (await OrderEndpoints.DeliveryProgress(db, [order], ct))[order.Id];
        if (next is not null)
        {
            continuation = OrderEndpoints.Response(order, await OrderCargoAvailability.Pending(db, [d.OrderId], ct), [next]).Dispatches![0];
        }
        var collected = await DeliveryContainerReturns.Received(db, [d.Id], ct);
        return new(d.Id, d.Status, d.Version, d.StartedAt, d.DeliveredAt, d.DeliveredAmount, d.PaidAmount, continuation, progress, collected.GetValueOrDefault(d.Id) ?? []);
    }

    private static async Task<(Order? Order, OrderDispatch? Dispatch, OperationalShift? Shift)> Lock(
        Guid orderId, Guid dispatchId, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        // Scope and ownership are checked before looking up any idempotency record.
        var reference = await (from d in db.OrderDispatches.AsNoTracking() join s in db.OperationalShifts on d.ShiftId equals s.Id
            where d.Id == dispatchId && d.OrderId == orderId && s.DriverUserId == ctx.UserId && s.MembershipId == ctx.MembershipId
            select new { d.UnitId }).SingleOrDefaultAsync(ct);
        if (reference is null || !ctx.CanAccessUnit(reference.UnitId)) return (null, null, null);
        var order = await OrderAssignmentEndpoints.LockOrder(orderId, db, ctx, ct);
        if (order is null) return (null, null, null);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM units WHERE id = {order.UnitId} FOR UPDATE", ct);
        var dispatch = order.Dispatches.Single(d => d.Id == dispatchId);
        var shift = await db.OperationalShifts.FromSqlInterpolated($"SELECT * FROM operational_shifts WHERE id = {dispatch.ShiftId} FOR UPDATE").SingleAsync(ct);
        var member = await db.Memberships.FromSqlInterpolated($"SELECT * FROM tenant_memberships WHERE id = {shift.MembershipId} FOR SHARE").SingleAsync(ct);
        if (!member.IsActive || (!member.AllUnits && !await db.MembershipUnits.AnyAsync(m => m.MembershipId == member.Id && m.UnitId == shift.UnitId, ct))
            || !await (from r in db.MembershipRoles join p in db.RolePermissions on r.RoleId equals p.RoleId where r.MembershipId == member.Id && p.Permission == Permissions.ShiftsOperate select r).AnyAsync(ct)) return (null, null, null);
        return (order, dispatch, shift);
    }
    private static async Task<IResult?> Replay(Guid operationId, string hash, OrderDispatch dispatch, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        var previous = await db.OrderEvents.AsNoTracking().SingleOrDefaultAsync(e => e.Id == operationId, ct);
        if (previous is null) return null;
        return previous.RequestHash == hash && previous.ActorMembershipId == ctx.MembershipId && previous.OrderId == dispatch.OrderId
            ? Results.Ok(await Receipt(dispatch, operationId, db, ct)) : Conflict("delivery_operation_conflict");
    }

    private static async Task<IResult> Start(Guid orderId, Guid dispatchId, StartDeliveryRequest request, AppDbContext db, TenantContext ctx, MapPositionUpdates updates, CancellationToken ct)
    {
        if (request.OperationId == Guid.Empty || request.ExpectedVersion < 1 || request.OccurredAt == default) return Results.BadRequest();
        var (order, dispatch, shift) = await Lock(orderId, dispatchId, db, ctx, ct);
        if (order is null) return Results.NotFound();
        var hash = Hash(dispatchId, "started", request, ctx.MembershipId!.Value);
        if (await Replay(request.OperationId, hash, dispatch!, db, ctx, ct) is { } replay) return replay;
        if (dispatch!.Version != request.ExpectedVersion) return Conflict("delivery_version_conflict");
        if (dispatch.Status != "assigned" || shift!.Status != "open") return Conflict("delivery_state_conflict");
        if (!await db.Units.AnyAsync(u => u.Id == shift.UnitId && u.IsActive, ct)) return Conflict("delivery_unit_inactive");
        var now = Now();
        dispatch.Status = "in_delivery"; dispatch.StartedAt = now; dispatch.StartedOnDeviceAt = request.OccurredAt.ToUniversalTime(); dispatch.Version++;
        order.UpdatedAt = now; order.Version++; shift.Version++;
        OrderAssignmentEndpoints.SyncAssignment(order);
        if (await OrderEndpoints.Save(order, request.OperationId, "started", hash, db, ctx, ct) is { } error) return error;
        updates.ItineraryChanged(order.TenantId, order.UnitId, shift.Id);
        return Results.Ok(await Receipt(dispatch, request.OperationId, db, ct));
    }

    private static async Task<IResult> Complete(Guid orderId, Guid dispatchId, CompleteDeliveryRequest request, AppDbContext db, TenantContext ctx, MapPositionUpdates updates, CancellationToken ct)
    {
        if (request.OperationId == Guid.Empty || request.ExpectedVersion < 1 || request.OccurredAt == default || request.Items is null || request.Items.Length is < 1 or > 50
            || request.Items.Any(i => i is null || i.DeliveredQuantity < 0 || i.CollectedQuantity < 0 || i.CollectedQuantity > i.DeliveredQuantity)
            || request.Items.Select(i => i.OrderItemId).Distinct().Count() != request.Items.Length
            || request.Items.All(i => i.DeliveredQuantity == 0) || request.PaidAmount < 0 || decimal.Round(request.PaidAmount, 2) != request.PaidAmount
            || request.ContainerReturns is { Length: > 50 } || (request.ContainerReturns?.Any(r => r is null || r.ProductId == Guid.Empty || r.Quantity <= 0) ?? false)
            || (request.ContainerReturns?.Select(r => r.ProductId).Distinct().Count() ?? 0) != (request.ContainerReturns?.Length ?? 0)
            || request.PaymentMethod is not ("cash" or "card" or "pix" or "unspecified") || (request.PaidAmount > 0 && request.PaymentMethod == "unspecified")) return Results.BadRequest();
        var (order, dispatch, shift) = await Lock(orderId, dispatchId, db, ctx, ct);
        if (order is null) return Results.NotFound();
        // Keep the legacy hash for confirmations without additional returns, including queued offline retries.
        object hashBody = request.ContainerReturns is { Length: > 0 } ? request : new {
            request.OperationId, request.ExpectedVersion, request.OccurredAt, request.Items, request.PaidAmount, request.PaymentMethod };
        var hash = Hash(dispatchId, "delivered", hashBody, ctx.MembershipId!.Value);
        if (await Replay(request.OperationId, hash, dispatch!, db, ctx, ct) is { } replay) return replay;
        if (dispatch!.Version != request.ExpectedVersion) return Conflict("delivery_version_conflict");
        if (dispatch.Status != "in_delivery" || shift!.Status == "closed") return Conflict("delivery_state_conflict");
        if (request.Items.Length != dispatch.Items.Count || request.Items.Any(r => !dispatch.Items.Any(i => i.OrderItemId == r.OrderItemId))) return Results.BadRequest();
        var priorReturns = request.ContainerReturns ?? [];
        if (priorReturns.Any(r => !dispatch.Items.Any(i => i.ProductId == r.ProductId))) return Conflict("delivery_container_returns_invalid");
        // All debt returns, both at the base and at the customer, acquire this same unit lock first.
        var debts = priorReturns.Length == 0 ? [] : await db.ContainerDebts.Where(d => d.CustomerId == order.CustomerId && d.UnitId == order.UnitId
                && priorReturns.Select(r => r.ProductId).Contains(d.ProductId) && d.ReturnedQuantity < d.Quantity)
            .OrderBy(d => d.CreatedAt).ThenBy(d => d.Id).ToArrayAsync(ct);
        if (priorReturns.Any(r => r.Quantity > debts.Where(d => d.ProductId == r.ProductId).Sum(d => (long)d.Quantity - d.ReturnedQuantity)))
            return Conflict("delivery_container_returns_invalid");
        foreach (var item in dispatch.Items)
        {
            var outcome = request.Items.Single(i => i.OrderItemId == item.OrderItemId);
            if (outcome.DeliveredQuantity > item.Quantity || (item.Mode != "exchange" && outcome.CollectedQuantity != 0)
                || (item.Mode == "exchange" && outcome.DeliveredQuantity > outcome.CollectedQuantity
                    && !order.AllowContainerReturnLaterSnapshot)) return Conflict("delivery_quantities_invalid");
        }
        var amount = dispatch.Items.Sum(i => i.UnitPrice * request.Items.Single(r => r.OrderItemId == i.OrderItemId).DeliveredQuantity);
        if (request.PaidAmount > amount || (request.PaidAmount < amount && !order.AllowPayLaterSnapshot)) return Conflict("delivery_payment_invalid");
        // Unit/shift locks serialize deliveries, reloads and returns. Do not consume another trip's reservation.
        var pending = await OrderCargoAvailability.Pending(db, [orderId], ct);
        foreach (var group in dispatch.Items.GroupBy(i => i.ProductId))
        {
            var missing = pending.GetValueOrDefault(dispatchId)?.SingleOrDefault(p => p.ProductId == group.Key);
            var plannedFull = group.Sum(i => i.Mode == "empty_container" ? 0L : i.Quantity);
            var plannedEmpty = group.Sum(i => i.Mode == "empty_container" ? (long)i.Quantity : 0L);
            var deliveredFull = group.Sum(i => i.Mode == "empty_container" ? 0L : request.Items.Single(r => r.OrderItemId == i.OrderItemId).DeliveredQuantity);
            var deliveredEmpty = group.Sum(i => i.Mode == "empty_container" ? (long)request.Items.Single(r => r.OrderItemId == i.OrderItemId).DeliveredQuantity : 0L);
            if (deliveredFull > plannedFull - (missing?.MissingFull ?? 0) || deliveredEmpty > plannedEmpty - (missing?.MissingEmpty ?? 0))
                return Conflict("delivery_cargo_insufficient");
        }
        if (dispatch.Items.Any(i => request.Items.Single(r => r.OrderItemId == i.OrderItemId).DeliveredQuantity < i.Quantity)
            && order.Dispatches.Max(d => d.Number) == int.MaxValue) return Conflict("delivery_state_conflict");
        var now = Now();
        var actor = await (from m in db.Memberships join u in db.Users on m.UserId equals u.Id where m.Id == ctx.MembershipId select m.DisplayName ?? u.Name ?? u.UserName!).SingleAsync(ct);
        foreach (var group in dispatch.Items.GroupBy(i => i.ProductId))
        {
            var full = group.Sum(i => i.Mode == "empty_container" ? 0L : request.Items.Single(r => r.OrderItemId == i.OrderItemId).DeliveredQuantity);
            var toReturn = priorReturns.SingleOrDefault(r => r.ProductId == group.Key)?.Quantity ?? 0;
            var empty = group.Sum(i => (long)request.Items.Single(r => r.OrderItemId == i.OrderItemId).CollectedQuantity - (i.Mode == "empty_container" ? request.Items.Single(r => r.OrderItemId == i.OrderItemId).DeliveredQuantity : 0L)) + toReturn;
            if (full == 0 && empty == 0 && toReturn == 0) continue;
            var balance = await db.ShiftCargoBalances.SingleOrDefaultAsync(b => b.ShiftId == shift!.Id && b.ProductId == group.Key, ct);
            if (balance is null)
            {
                if (full != 0 || empty < 0) return Conflict("delivery_cargo_insufficient");
                balance = new ShiftCargoBalance { TenantId = order.TenantId, ShiftId = shift!.Id, UnitId = order.UnitId, ProductId = group.Key };
                db.ShiftCargoBalances.Add(balance);
            }
            if (balance.FullQuantity < full || (long)balance.EmptyQuantity + empty < 0 || (long)balance.EmptyQuantity + empty > int.MaxValue) return Conflict("delivery_cargo_insufficient");
            balance.FullQuantity -= (int)full; balance.EmptyQuantity += (int)empty; balance.Version++;
            var cargoMovement = new ShiftCargoMovement { TenantId = order.TenantId, Id = Guid.NewGuid(), ShiftId = shift!.Id, UnitId = order.UnitId,
                ProductId = group.Key, Kind = "delivery", FullDelta = -(int)full, EmptyDelta = (int)empty, FullAfter = balance.FullQuantity, EmptyAfter = balance.EmptyQuantity,
                Reason = $"PEDIDO #{order.Number:000000} · VIAGEM {dispatch.Number}", RequestHash = hash, ActorMembershipId = ctx.MembershipId!.Value, DispatchId = dispatchId, OccurredAt = now };
            // One movement per trip/product preserves the net physical change; ledger entries record prior collections separately.
            db.ShiftCargoMovements.Add(cargoMovement);
            foreach (var debt in debts.Where(d => d.ProductId == group.Key))
            {
                if (toReturn == 0) break;
                var quantity = Math.Min(toReturn, debt.Quantity - debt.ReturnedQuantity);
                debt.ReturnedQuantity += quantity; debt.Version++; toReturn -= quantity;
                var entry = new ContainerLedgerEntry { TenantId = order.TenantId, Id = Guid.NewGuid(), DebtId = debt.Id,
                    Kind = "return", Quantity = quantity, PendingAfter = debt.Quantity - debt.ReturnedQuantity,
                    Reason = $"RECOLHIDO PELO ENTREGADOR · PEDIDO #{order.Number:000000} · VIAGEM {dispatch.Number}", RequestHash = hash,
                    ActorMembershipId = ctx.MembershipId!.Value, ActorName = actor, ShiftCargoMovementId = cargoMovement.Id, OccurredAt = now };
                db.ContainerLedgerEntries.Add(entry);
                db.AuditEvents.Add(new AuditEvent { TenantId = order.TenantId, ActorUserId = ctx.UserId!.Value, EntityId = entry.Id, Action = "container.return.collected" });
            }
        }
        foreach (var item in dispatch.Items)
        {
            var outcome = request.Items.Single(i => i.OrderItemId == item.OrderItemId);
            item.DeliveredQuantity = outcome.DeliveredQuantity; item.CollectedQuantity = outcome.CollectedQuantity;
            var deferred = item.Mode == "exchange" ? outcome.DeliveredQuantity - outcome.CollectedQuantity : 0;
            if (deferred == 0) continue;
            var debt = new ContainerDebt { TenantId = order.TenantId, Id = Guid.NewGuid(), CustomerId = order.CustomerId, UnitId = order.UnitId, ProductId = item.ProductId,
                DispatchId = dispatchId, Quantity = deferred, PolicyVersion = order.ContainerPolicyVersion, Reference = $"PEDIDO #{order.Number:000000} · VIAGEM {dispatch.Number}", CreatedAt = now };
            db.ContainerDebts.Add(debt);
            db.ContainerLedgerEntries.Add(new ContainerLedgerEntry { TenantId = order.TenantId, Id = debt.Id, DebtId = debt.Id, Kind = "pending", Quantity = deferred, PendingAfter = deferred,
                Reason = "DEVOLUÇÃO POSTERIOR NA ENTREGA", RequestHash = hash, ActorMembershipId = ctx.MembershipId!.Value, ActorName = actor, OccurredAt = now });
            db.AuditEvents.Add(new AuditEvent { TenantId = order.TenantId, ActorUserId = ctx.UserId!.Value, EntityId = debt.Id, Action = "container.pending.created" });
        }
        dispatch.Status = "delivered"; dispatch.DeliveredAt = now; dispatch.DeliveredOnDeviceAt = request.OccurredAt.ToUniversalTime();
        dispatch.DeliveredAmount = amount; dispatch.PaidAmount = request.PaidAmount; dispatch.PaymentMethod = request.PaymentMethod; dispatch.Version++;
        shift!.Version++;
        // Flush immutable outcomes first so allocation constraints see only actual quantities
        // before inserting the continuation. Both saves stay in the tenant request transaction.
        await db.SaveChangesAsync(ct);
        if (shift.Status == "open" && dispatch.Items.Any(i => i.DeliveredQuantity < i.Quantity))
        {
            var next = new OrderDispatch { TenantId = order.TenantId, Id = request.OperationId, OrderId = order.Id, UnitId = order.UnitId,
                Number = order.Dispatches.Max(d => d.Number) + 1, ShiftId = shift.Id, ActorMembershipId = ctx.MembershipId!.Value,
                DriverName = shift.DriverName, VehicleName = shift.VehicleName, VehiclePlate = shift.VehiclePlate, AssignedAt = now };
            foreach (var item in dispatch.Items.Where(i => i.DeliveredQuantity < i.Quantity))
                next.Items.Add(new OrderDispatchItem { TenantId = item.TenantId, OrderId = item.OrderId, DispatchId = next.Id, OrderItemId = item.OrderItemId,
                    ProductId = item.ProductId, ProductName = item.ProductName, ProductCode = item.ProductCode, ProductVersion = item.ProductVersion,
                    Position = item.Position, Mode = item.Mode, UnitPrice = item.UnitPrice, Quantity = item.Quantity - item.DeliveredQuantity!.Value,
                    DeferredContainerQuantity = item.Mode != "exchange" ? 0 : Math.Max(0, Math.Min(item.Quantity - item.DeliveredQuantity.Value,
                        item.DeferredContainerQuantity - (item.DeliveredQuantity.Value - item.CollectedQuantity!.Value))) });
            if (next.Items.Count > 0) { order.Dispatches.Add(next); db.OrderDispatches.Add(next); }
        }
        order.UpdatedAt = now; order.Version++;
        OrderAssignmentEndpoints.SyncAssignment(order);
        if (await OrderEndpoints.Save(order, request.OperationId, "delivered", hash, db, ctx, ct) is { } error) return error;
        updates.ItineraryChanged(order.TenantId, order.UnitId, shift.Id);
        return Results.Ok(await Receipt(dispatch, request.OperationId, db, ct));
    }
}
