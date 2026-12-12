using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using OnEntrega.Api.Tenancy;
using OnEntrega.Application.Access;
using OnEntrega.Application.Maps;
using OnEntrega.Contracts.V1;
using OnEntrega.Domain.Access;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Endpoints;

// A small, short-lived cache of geometry only. Access and current coordinates are checked before every lookup.
public sealed class OperationRouteCache : IDisposable
{
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 64 });
    public sealed record Key(Guid TenantId, Guid OrderId, Guid ShiftId, MapPoint Origin, MapPoint Destination, string Mode);
    public PlannedRoute? Get(Key key) => cache.Get<PlannedRoute>(key);
    public void Set(Key key, PlannedRoute route) => cache.Set(key, route, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30), Size = 1 });
    public void Dispose() => cache.Dispose();
}

public static class OperationRouteEndpoints
{
    private static IResult Failure(int status, string message) => Results.Problem(statusCode: status, title: message,
        extensions: new Dictionary<string, object?> { ["message"] = message });
    public static void MapOperationRouteEndpoints(this RouteGroupBuilder tenant)
    {
        tenant.MapPost("/orders/{orderId:guid}/route", Calculate)
            .AddEndpointFilter(new PermissionFilter(Permissions.OrdersRead))
            .AddEndpointFilter(new PermissionFilter(Permissions.ShiftsRead)).RequireRateLimiting("routing");
        tenant.MapPost("/orders/{orderId:guid}/dispatches/{dispatchId:guid}/route", DriverRoute)
            .AddEndpointFilter(new PermissionFilter(Permissions.ShiftsOperate)).RequireRateLimiting("routing");
    }

    private static async Task<IResult> DriverRoute(Guid orderId, Guid dispatchId, AppDbContext db, TenantContext ctx,
        IRoutePlanner planner, OperationRouteCache cache, CancellationToken ct)
    {
        // The app can request only its own active trip; never trust a client-supplied driver or shift.
        var shiftId = await (from d in db.OrderDispatches.AsNoTracking()
            join s in db.OperationalShifts on new { d.TenantId, d.ShiftId } equals new { s.TenantId, ShiftId = s.Id }
            where d.Id == dispatchId && d.OrderId == orderId && d.UnitId == s.UnitId
                && (d.Status == "assigned" || d.Status == "in_delivery") && s.DriverUserId == ctx.UserId
                && (ctx.AllUnits || ctx.UnitIds.Contains(s.UnitId))
            select (Guid?)s.Id).SingleOrDefaultAsync(ct);
        return shiftId is null ? Results.NotFound()
            : await Calculate(orderId, new(shiftId.Value), db, ctx, planner, cache, ct);
    }

    private static async Task<IResult> Calculate(Guid orderId, MapRouteRequest request, AppDbContext db, TenantContext ctx,
        IRoutePlanner planner, OperationRouteCache cache, CancellationToken ct)
    {
        var order = await db.Orders.AsNoTracking().Where(o => o.Id == orderId && (ctx.AllUnits || ctx.UnitIds.Contains(o.UnitId)))
            .Select(o => new { o.UnitId, o.Status, o.DestinationLatitude, o.DestinationLongitude }).SingleOrDefaultAsync(ct);
        if (order is null) return Results.NotFound();
        if (order.Status is not ("pending" or "assigned" or "in_delivery"))
            return Failure(409, "O pedido já foi finalizado. Atualize a operação.");
        var shift = await (from s in db.OperationalShifts.AsNoTracking()
            join v in db.Vehicles on new { s.TenantId, s.VehicleId } equals new { v.TenantId, VehicleId = v.Id }
            where s.Id == request.ShiftId && s.UnitId == order.UnitId && s.Status == "open" && v.IsActive && v.UnitId == s.UnitId
                && db.Users.Any(u => u.Id == s.DriverUserId && u.IsActive)
                && db.Units.Any(u => u.Id == s.UnitId && u.IsActive)
                && db.Memberships.Any(m => m.Id == s.MembershipId && m.IsActive && (m.AllUnits || db.MembershipUnits.Any(mu => mu.MembershipId == m.Id && mu.UnitId == s.UnitId)))
                && (from r in db.MembershipRoles join p in db.RolePermissions on r.RoleId equals p.RoleId
                    where r.MembershipId == s.MembershipId && p.Permission == Permissions.ShiftsOperate select r).Any()
            select new { s.Latitude, s.Longitude, s.LocationCapturedAt, v.Type }).SingleOrDefaultAsync(ct);
        if (shift is null) return Results.NotFound();
        if (!order.DestinationLatitude.HasValue || !order.DestinationLongitude.HasValue)
            return Failure(409, "Marque o destino do pedido antes de calcular a rota.");
        var now = DateTimeOffset.UtcNow;
        if (!shift.Latitude.HasValue || !shift.Longitude.HasValue || !shift.LocationCapturedAt.HasValue
            || shift.LocationCapturedAt < now.AddSeconds(-120) || shift.LocationCapturedAt > now.AddSeconds(15))
            return Failure(409, "Aguardando uma localização recente do entregador para calcular a rota.");
        if (!planner.Available) return Failure(503, "Cálculo de rotas ainda não configurado.");
        var origin = new MapPoint(shift.Latitude.Value, shift.Longitude.Value);
        var destination = new MapPoint(order.DestinationLatitude.Value, order.DestinationLongitude.Value);
        var mode = shift.Type switch { "motorcycle" => "motorcycle", "pickup" => "light_truck", _ => "drive" };
        var key = new OperationRouteCache.Key(ctx.TenantId!.Value, orderId, request.ShiftId, origin, destination, mode);
        try
        {
            var route = cache.Get(key);
            if (route is null)
            {
                route = await planner.CalculateAsync(new(origin.Latitude, origin.Longitude), new(destination.Latitude, destination.Longitude), mode, ct);
                if (route is null) return Failure(422, "Não foi encontrado um percurso pelas ruas entre estes pontos.");
                cache.Set(key, route);
            }
            return Results.Ok(new MapRouteResponse(orderId, request.ShiftId, origin, destination, shift.LocationCapturedAt.Value,
                DateTimeOffset.UtcNow, mode, route.Coordinates, route.DistanceMeters, route.DurationSeconds));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException)
        { return Failure(503, "Não foi possível calcular a rota agora. Tente novamente em instantes."); }
    }
}
