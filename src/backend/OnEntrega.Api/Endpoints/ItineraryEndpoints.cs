using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using OnEntrega.Api.Realtime;
using OnEntrega.Application.Access;
using OnEntrega.Application.Maps;
using OnEntrega.Contracts.V1;
using OnEntrega.Domain.Access;
using OnEntrega.Domain.Operations;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Endpoints;

public sealed class ItineraryGeometryCache : IDisposable
{
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 64 });
    public sealed record Key(Guid TenantId, Guid ShiftId, string Version, MapPoint Origin, string Mode);
    public PlannedRoute? Get(Key key) => cache.Get<PlannedRoute>(key);
    public void Set(Key key, PlannedRoute route) => cache.Set(key, route,
        new MemoryCacheEntryOptions { Size = 1, AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30) });
    public void Dispose() => cache.Dispose();
}

public static class ItineraryEndpoints
{
    public static void MapItineraryEndpoints(this RouteGroupBuilder tenant)
    {
        tenant.MapGet("/shifts/{shiftId:guid}/itinerary", Get).RequireRateLimiting("map-live");
        tenant.MapPut("/shifts/{shiftId:guid}/itinerary", Reorder).RequireRateLimiting("map-live");
        tenant.MapPost("/shifts/{shiftId:guid}/itinerary/route", Calculate).RequireRateLimiting("routing");
    }
    private static IResult Failure(int status, string message) => Results.Problem(statusCode: status, title: message,
        extensions: new Dictionary<string, object?> { ["message"] = message });
    private static bool Central(TenantContext ctx) => ctx.HasPermission(Permissions.OrdersRead) && ctx.HasPermission(Permissions.ShiftsRead);
    private static bool Editable(TenantContext ctx, OperationalShift shift) =>
        Central(ctx) && ctx.HasPermission(Permissions.OrdersManage)
        || shift.DriverUserId == ctx.UserId && shift.MembershipId == ctx.MembershipId && ctx.HasPermission(Permissions.ShiftsOperate);

    private static async Task<OperationalShift?> AuthorizedShift(Guid shiftId, AppDbContext db, TenantContext ctx, CancellationToken ct) =>
        await db.OperationalShifts.AsNoTracking().Where(s => s.Id == shiftId && s.Status == "open"
            && (ctx.AllUnits || ctx.UnitIds.Contains(s.UnitId))
            && (Central(ctx) || ctx.HasPermission(Permissions.ShiftsOperate) && s.DriverUserId == ctx.UserId && s.MembershipId == ctx.MembershipId)
            && db.Users.Any(u => u.Id == s.DriverUserId && u.IsActive)
            && db.Units.Any(u => u.Id == s.UnitId && u.IsActive)
            && db.Vehicles.Any(v => v.Id == s.VehicleId && v.UnitId == s.UnitId && v.IsActive)
            && db.Memberships.Any(m => m.Id == s.MembershipId && m.IsActive && (m.AllUnits || db.MembershipUnits.Any(mu => mu.MembershipId == m.Id && mu.UnitId == s.UnitId)))
            && (from r in db.MembershipRoles join p in db.RolePermissions on r.RoleId equals p.RoleId
                where r.MembershipId == s.MembershipId && p.Permission == Permissions.ShiftsOperate select r).Any())
            .SingleOrDefaultAsync(ct);

    private static async Task<ItineraryResponse> Plan(OperationalShift shift, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        var rows = await (from d in db.OrderDispatches.AsNoTracking()
            join o in db.Orders.AsNoTracking() on d.OrderId equals o.Id
            join ordered in db.ShiftItineraryStops.AsNoTracking() on new { d.ShiftId, DispatchId = d.Id }
                equals new { ordered.ShiftId, ordered.DispatchId } into sequence
            from ordered in sequence.DefaultIfEmpty()
            where d.ShiftId == shift.Id && d.UnitId == shift.UnitId && (d.Status == "assigned" || d.Status == "in_delivery")
            orderby ordered == null, ordered == null ? 0 : ordered.Position, d.AssignedAt, d.Id
            select new { d.Id, d.OrderId, d.Number, d.Status, d.Version, o.CustomerName, OrderNumber = o.Number,
                Address = o.Address.Street + ", " + o.Address.Number + " — " + o.Address.Neighborhood + ", " + o.Address.City + "/" + o.Address.State,
                o.DestinationLatitude, o.DestinationLongitude, o.DestinationVersion }).ToArrayAsync(ct);
        var pending = await OrderCargoAvailability.Pending(db, rows.Select(r => r.OrderId).Distinct().ToArray(), ct);
        var stops = rows.Select((r, i) => new ItineraryStopResponse(i + 1, r.Id, r.OrderId, r.OrderNumber, r.Number,
            r.CustomerName, r.Address, r.Status, r.DestinationLatitude.HasValue
                ? new(r.DestinationLatitude.Value, r.DestinationLongitude!.Value) : null, r.DestinationVersion,
            pending.GetValueOrDefault(r.Id) ?? [])).ToArray();
        // A concurrency token for this plan, not an authorization credential. GPS does not change it.
        var version = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
            rows.Select(r => new { r.Id, r.Status, r.Version, r.DestinationVersion, r.DestinationLatitude, r.DestinationLongitude })))));
        return new(shift.Id, shift.DriverName, version, Editable(ctx, shift), stops);
    }
    private static async Task<IResult> Get(Guid shiftId, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        var shift = await AuthorizedShift(shiftId, db, ctx, ct);
        return shift is null ? Results.NotFound() : Results.Ok(await Plan(shift, db, ctx, ct));
    }
    private static async Task<IResult> Reorder(Guid shiftId, ReorderItineraryRequest request, AppDbContext db,
        TenantContext ctx, MapPositionUpdates updates, CancellationToken ct)
    {
        if (request.DispatchIds is null || request.DispatchIds.Length > 500 || request.DispatchIds.Any(id => id == Guid.Empty)
            || request.DispatchIds.Distinct().Count() != request.DispatchIds.Length || string.IsNullOrEmpty(request.ExpectedVersion)) return Results.BadRequest();
        var shift = await AuthorizedShift(shiftId, db, ctx, ct);
        if (shift is null) return Results.NotFound();
        if (!Editable(ctx, shift)) return Results.Forbid();
        // Same unit -> shift lock order as assignments/deliveries; no business order/history is rewritten.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM units WHERE id = {shift.UnitId} FOR UPDATE", ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM operational_shifts WHERE id = {shift.Id} FOR UPDATE", ct);
        shift = await AuthorizedShift(shiftId, db, ctx, ct);
        if (shift is null) return Results.NotFound();
        var plan = await Plan(shift, db, ctx, ct);
        var current = plan.Stops.Select(s => s.DispatchId).ToArray();
        if (current.SequenceEqual(request.DispatchIds)) return Results.Ok(plan); // Safe replay of the same desired sequence.
        if (plan.Version != request.ExpectedVersion || !current.ToHashSet().SetEquals(request.DispatchIds))
            return Failure(409, "O itinerário mudou. Atualize as paradas antes de salvar a nova ordem.");
        await db.ShiftItineraryStops.Where(s => s.ShiftId == shiftId).ExecuteDeleteAsync(ct);
        db.ShiftItineraryStops.AddRange(request.DispatchIds.Select((id, index) => new ShiftItineraryStop {
            TenantId = ctx.TenantId!.Value, UnitId = shift.UnitId, ShiftId = shift.Id, DispatchId = id, Position = index }));
        db.AuditEvents.Add(new AuditEvent { TenantId = ctx.TenantId!.Value, ActorUserId = ctx.UserId!.Value,
            EntityId = shift.Id, Action = "itinerary.reordered" });
        await db.SaveChangesAsync(ct);
        if (ctx.UserId != shift.DriverUserId)
            updates.NotifyDriver(new(Guid.NewGuid(), ctx.TenantId!.Value, shift.UnitId, shift.Id, shift.DriverUserId,
                "itinerary_reordered", null, null, null, DateTimeOffset.UtcNow));
        updates.ItineraryChanged(ctx.TenantId!.Value, shift.UnitId, shift.Id);
        return Results.Ok(await Plan(shift, db, ctx, ct));
    }
    private static async Task<IResult> Calculate(Guid shiftId, AppDbContext db, TenantContext ctx, IRoutePlanner planner,
        ItineraryGeometryCache cache, CancellationToken ct)
    {
        var shift = await AuthorizedShift(shiftId, db, ctx, ct);
        if (shift is null) return Results.NotFound();
        var plan = await Plan(shift, db, ctx, ct);
        if (plan.Stops.Length == 0) return Failure(409, "Nenhuma entrega ativa neste itinerário.");
        if (plan.Stops.Length > 50) return Failure(422, "O percurso aceita até 50 paradas por cálculo. Reduza as entregas ativas deste turno.");
        if (plan.Stops.Any(s => s.Destination is null)) return Failure(409, "Marque o destino de todas as paradas antes de calcular o itinerário.");
        var now = DateTimeOffset.UtcNow;
        if (!shift.Latitude.HasValue || !shift.Longitude.HasValue || !shift.LocationCapturedAt.HasValue
            || shift.LocationCapturedAt < now.AddSeconds(-120) || shift.LocationCapturedAt > now.AddSeconds(15))
            return Failure(409, "Aguardando uma localização recente do entregador para calcular o itinerário.");
        if (!planner.Available) return Failure(503, "Cálculo de rotas ainda não configurado.");
        var vehicleType = await db.Vehicles.Where(v => v.Id == shift.VehicleId).Select(v => v.Type).SingleAsync(ct);
        var mode = vehicleType switch { "motorcycle" => "motorcycle", "pickup" => "light_truck", _ => "drive" };
        var origin = new MapPoint(shift.Latitude.Value, shift.Longitude.Value);
        var key = new ItineraryGeometryCache.Key(ctx.TenantId!.Value, shift.Id, plan.Version, origin, mode);
        try
        {
            var route = cache.Get(key);
            if (route is null)
            {
                var points = new List<RouteLocation> { new(origin.Latitude, origin.Longitude) };
                foreach (var stop in plan.Stops)
                {
                    var point = new RouteLocation(stop.Destination!.Latitude, stop.Destination.Longitude);
                    if (points[^1] != point) points.Add(point);
                }
                route = points.Count == 1 ? new PlannedRoute([[[origin.Longitude, origin.Latitude], [origin.Longitude, origin.Latitude]]], 0, 0)
                    : await planner.CalculateAsync(points, mode, ct);
                if (route is null) return Failure(422, "Não foi encontrado um percurso pelas ruas para estas paradas.");
                cache.Set(key, route);
            }
            var current = await AuthorizedShift(shiftId, db, ctx, ct);
            if (current is null) return Results.NotFound();
            var fresh = await Plan(current, db, ctx, ct);
            if (fresh.Version != plan.Version) return Failure(409, "O itinerário mudou durante o cálculo. Atualize e recalcule.");
            return Results.Ok(new MapRouteResponse(plan.Stops[0].OrderId, shift.Id, origin, plan.Stops[^1].Destination!,
                shift.LocationCapturedAt.Value, DateTimeOffset.UtcNow, mode, route.Coordinates, route.DistanceMeters,
                route.DurationSeconds, fresh.Stops, fresh.Version));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException)
        { return Failure(503, "Não foi possível calcular o itinerário agora. Tente novamente."); }
    }
}
