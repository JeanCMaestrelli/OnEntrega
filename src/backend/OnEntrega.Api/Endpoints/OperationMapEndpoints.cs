using Microsoft.EntityFrameworkCore;
using OnEntrega.Api.Tenancy;
using OnEntrega.Api.Realtime;
using OnEntrega.Application.Access;
using OnEntrega.Application.Maps;
using OnEntrega.Contracts.V1;
using OnEntrega.Domain.Access;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Endpoints;

public static class OperationMapEndpoints
{
    public static void MapOperationMapEndpoints(this RouteGroupBuilder tenant)
    {
        tenant.MapOperationRouteEndpoints();
        tenant.MapItineraryEndpoints();
        tenant.MapGet("/operation-map", Get).AddEndpointFilter(new PermissionFilter(Permissions.OrdersRead));
        tenant.MapPut("/shifts/{shiftId:guid}/position", Report)
            .AddEndpointFilter(new PermissionFilter(Permissions.ShiftsOperate)).RequireRateLimiting("positions");
        tenant.MapPut("/orders/{orderId:guid}/destination", Confirm)
            .AddEndpointFilter(new PermissionFilter(Permissions.OrdersManage));
        tenant.MapPost("/orders/{orderId:guid}/destination/search", Search)
            .AddEndpointFilter(new PermissionFilter(Permissions.OrdersManage)).RequireRateLimiting("geocoding");
    }

    private static bool ValidPoint(double latitude, double longitude) => double.IsFinite(latitude)
        && double.IsFinite(longitude) && Math.Abs(latitude) <= 90 && Math.Abs(longitude) <= 180;
    private static IQueryable<OnEntrega.Domain.Orders.Order> Orders(AppDbContext db, TenantContext ctx) =>
        db.Orders.Where(o => ctx.AllUnits || ctx.UnitIds.Contains(o.UnitId));

    private static async Task<IResult> Get(Guid? unitId, Guid? orderId, AppDbContext db, TenantContext ctx, IAddressGeocoder geocoder, IRoutePlanner planner, CancellationToken ct)
    {
        var units = await db.Units.AsNoTracking().Where(u => ctx.AllUnits || ctx.UnitIds.Contains(u.Id))
            .OrderByDescending(u => u.IsActive).ThenBy(u => u.Name).Select(u => new MapUnit(u.Id, u.Name,
                u.Latitude.HasValue ? new MapPoint(u.Latitude.Value, u.Longitude!.Value) : null)).ToArrayAsync(ct);
        if (unitId.HasValue && !units.Any(u => u.Id == unitId)) return Results.NotFound();
        var selected = unitId ?? units.FirstOrDefault()?.Id;
        var readDrivers = ctx.HasPermission(Permissions.ShiftsRead);
        var orders = Orders(db, ctx).AsNoTracking().Where(o => o.UnitId == selected
            && (o.Status == "pending" || o.Status == "assigned" || o.Status == "in_delivery"));
        var totalOrders = await orders.CountAsync(ct);
        var rows = await orders.OrderBy(o => orderId.HasValue && o.Id == orderId.Value ? 0 : 1)
            .ThenBy(o => o.CreatedAt).ThenBy(o => o.Id).Take(200).Select(o => new MapOrder(
            o.Id, o.Number, o.CustomerName,
            o.Address.Street + ", " + o.Address.Number + " — " + o.Address.Neighborhood + ", " + o.Address.City + "/" + o.Address.State + " · CEP " + o.Address.PostalCode,
            o.Status, o.Version, o.DestinationVersion,
            o.DestinationLatitude.HasValue ? new MapPoint(o.DestinationLatitude.Value, o.DestinationLongitude!.Value) : null,
            o.Dispatches.Where(d => d.Status == "assigned" || d.Status == "in_delivery").OrderBy(d => d.Number)
                .Select(d => new MapTrip(d.ShiftId, d.Number, d.DriverName, d.Status)).ToArray(),
            o.Items.Sum(i => (long)i.Quantity) - o.Dispatches.Where(d => d.Status != "withdrawn")
                .SelectMany(d => d.Items).Sum(i => (long)(i.DeliveredQuantity ?? i.Quantity)))).ToArrayAsync(ct);
        var shifts = db.OperationalShifts.AsNoTracking().Where(s => s.UnitId == selected && s.Status != "closed");
        var totalDrivers = readDrivers ? await shifts.CountAsync(ct) : 0;
        var drivers = readDrivers ? await (from s in shifts.OrderBy(s => s.DriverName).ThenBy(s => s.Id).Take(200)
            join vehicle in db.Vehicles on new { s.TenantId, s.VehicleId } equals new { vehicle.TenantId, VehicleId = vehicle.Id }
            select new MapDriver(s.Id, s.DriverName, s.VehicleName + " · " + s.VehiclePlate, s.Status,
                s.Latitude.HasValue ? new MapPoint(s.Latitude.Value, s.Longitude!.Value) : null,
                s.LocationAccuracy, s.LocationCapturedAt, s.LocationIsMocked, vehicle.Type, null, null, s.VehicleName, s.VehiclePlate)).ToArrayAsync(ct) : [];
        if (drivers.Length > 0)
        {
            // Fetch cargo for this authorised snapshot in batches, never once per driver or GPS event.
            var shiftIds = drivers.Select(d => d.ShiftId).ToArray();
            var reserved = (await OrderAssignmentEndpoints.Reservations(db, shiftIds, ct)).ToDictionary(r => (r.ShiftId, r.ProductId));
            var balances = await (from b in db.ShiftCargoBalances.AsNoTracking()
                join p in db.Products on new { b.TenantId, b.ProductId } equals new { p.TenantId, ProductId = p.Id }
                where b.UnitId == selected && shiftIds.Contains(b.ShiftId) && (b.FullQuantity > 0 || b.EmptyQuantity > 0)
                orderby p.Name, p.Id
                select new { b.ShiftId, b.ProductId, ProductName = p.Name, ProductKind = p.Kind, b.FullQuantity, b.EmptyQuantity }).ToArrayAsync(ct);
            var cargo = balances.GroupBy(b => b.ShiftId).ToDictionary(g => g.Key, g => g.Select(b => {
                var reservation = reserved.GetValueOrDefault((b.ShiftId, b.ProductId));
                return new MapCargo(b.ProductId, b.ProductName, b.FullQuantity, b.EmptyQuantity,
                    Math.Min(b.FullQuantity, reservation?.Full ?? 0), Math.Min(b.EmptyQuantity, reservation?.Empty ?? 0), b.ProductKind);
            }).ToArray());
            // Reservations cover all active trips of these shifts, including orders outside the map's 200-row limit.
            var productIds = reserved.Values.Select(r => r.ProductId).Distinct().ToArray();
            var products = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id))
                .Select(p => new { p.Id, p.Name, p.Kind }).ToDictionaryAsync(p => p.Id, ct);
            var possession = balances.ToDictionary(b => (b.ShiftId, b.ProductId));
            var pending = reserved.Values.Select(r => {
                var balance = possession.GetValueOrDefault((r.ShiftId, r.ProductId));
                var product = products[r.ProductId];
                return new { r.ShiftId, Item = new MapCargoPending(r.ProductId, product.Name,
                    Math.Max(0, r.Full - (balance?.FullQuantity ?? 0)), Math.Max(0, r.Empty - (balance?.EmptyQuantity ?? 0)), product.Kind) };
            }).Where(r => r.Item.MissingFull > 0 || r.Item.MissingEmpty > 0).GroupBy(r => r.ShiftId)
                .ToDictionary(g => g.Key, g => g.Select(r => r.Item).OrderBy(p => p.ProductName).ThenBy(p => p.ProductId).ToArray());
            drivers = drivers.Select(d => d with { Cargo = cargo.GetValueOrDefault(d.ShiftId) ?? [], PendingCargo = pending.GetValueOrDefault(d.ShiftId) ?? [] }).ToArray();
        }
        return Results.Ok(new OperationMapResponse(DateTimeOffset.UtcNow, selected, units, rows, drivers,
            readDrivers, geocoder.Available, totalOrders, totalDrivers, readDrivers && planner.Available));
    }

    private static async Task<IResult> Report(Guid shiftId, ReportPositionRequest request, AppDbContext db, TenantContext ctx,
        MapPositionUpdates updates, CancellationToken ct)
    {
        var result = await PositionReports.WriteAsync(shiftId, request, db, ctx, updates, ct);
        return result.Status switch
        {
            200 => Results.Ok(new { accepted = result.Accepted }),
            400 => Results.Problem(statusCode: 400, title: "Informe uma posição recente, com coordenadas e precisão válidas."),
            _ => Results.NotFound()
        };
    }

    private static async Task<IResult> Confirm(Guid orderId, ConfirmDestinationRequest request, AppDbContext db, TenantContext ctx, MapPositionUpdates updates, CancellationToken ct)
    {
        if (!ValidPoint(request.Latitude, request.Longitude) || request.Provider is not ("manual" or "geoapify")) return Results.BadRequest();
        var order = await Orders(db, ctx).Include(o => o.Items).SingleOrDefaultAsync(o => o.Id == orderId, ct);
        if (order is null) return Results.NotFound();
        if (order.Status is "delivered" or "cancelled") return Results.Problem(statusCode: 409, title: "O pedido já foi finalizado.");
        if (order.Version != request.ExpectedOrderVersion || order.DestinationVersion != request.ExpectedDestinationVersion)
            return Results.Problem(statusCode: 409, title: "O pedido ou o ponto foi alterado. Atualize o mapa antes de confirmar.");
        order.DestinationLatitude = request.Latitude; order.DestinationLongitude = request.Longitude;
        order.DestinationProvider = request.Provider; order.DestinationConfirmedAt = DateTimeOffset.UtcNow; order.DestinationVersion++;
        order.Version++; order.UpdatedAt = DateTimeOffset.UtcNow;
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(request))));
        if (await OrderEndpoints.Save(order, Guid.NewGuid(), "located", hash, db, ctx, ct, "Destino confirmado no mapa.") is { } failure) return failure;
        foreach (var shiftId in await db.OrderDispatches.Where(d => d.OrderId == orderId && (d.Status == "assigned" || d.Status == "in_delivery"))
            .Select(d => d.ShiftId).Distinct().ToArrayAsync(ct)) updates.ItineraryChanged(order.TenantId, order.UnitId, shiftId);
        return Results.Ok(new { order.DestinationVersion });
    }

    private static async Task<IResult> Search(Guid orderId, AppDbContext db, TenantContext ctx, IAddressGeocoder geocoder, CancellationToken ct)
    {
        var order = await Orders(db, ctx).AsNoTracking().SingleOrDefaultAsync(o => o.Id == orderId, ct);
        if (order is null) return Results.NotFound();
        if (!geocoder.Available) return Results.Problem(statusCode: 503, title: "Busca de endereços ainda não configurada. Marque o destino manualmente.");
        var address = order.Address;
        try
        {
            var results = await geocoder.SearchAsync(new(address.PostalCode, address.Street, address.Number, address.City, address.State), ct);
            return Results.Ok(GeocodingMatches.ForPostalCode(results, address.PostalCode)
                .Select(x => new GeocodingCandidate(x.Latitude, x.Longitude, x.Address, x.Precision, x.PostalCode!)));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        { return Results.Problem(statusCode: 503, title: "A busca de endereços está indisponível. Você pode marcar o destino manualmente."); }
    }
}
