using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnEntrega.Api.Tenancy;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Domain.Access;
using OnEntrega.Domain.Orders;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Endpoints;

public static class OrderEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static void MapOrderEndpoints(this RouteGroupBuilder tenant)
    {
        tenant.MapOrderAssignmentEndpoints();
        tenant.MapDeliveryEndpoints();
        tenant.MapGet("/orders", List).AddEndpointFilter(new PermissionFilter(Permissions.OrdersRead));
        tenant.MapGet("/orders/{orderId:guid}", Get).AddEndpointFilter(new PermissionFilter(Permissions.OrdersRead));
        tenant.MapGet("/orders/{orderId:guid}/events", Events).AddEndpointFilter(new PermissionFilter(Permissions.OrdersRead));
        tenant.MapPost("/orders", Create).AddEndpointFilter(new PermissionFilter(Permissions.OrdersManage));
        tenant.MapPut("/orders/{orderId:guid}", Update).AddEndpointFilter(new PermissionFilter(Permissions.OrdersManage));
        tenant.MapPost("/orders/{orderId:guid}/cancel", Cancel).AddEndpointFilter(new PermissionFilter(Permissions.OrdersManage));
    }
    private static bool Valid(object request) => Validator.TryValidateObject(request, new ValidationContext(request), [], true);
    private static bool ValidPage(int page, int size) => page > 0 && size is >= 1 and <= 100 && page <= int.MaxValue / size;
    private static DateTimeOffset Now() => new(DateTime.UtcNow.Ticks / 10 * 10, TimeSpan.Zero);
    private static string Hash(object request) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request, Json))));
    private static IResult Conflict(string code) => Results.Conflict(new { code });
    private static OrderDetailsRequest Normalize(OrderDetailsRequest details) => details with { Notes = string.IsNullOrWhiteSpace(details.Notes) ? null : RegistrationText.Upper(details.Notes) };
    private static bool ValidDetails(OrderDetailsRequest d) => Valid(d) && d.Items.All(i => i is not null && Valid(i) && i.DeferredContainerQuantity <= i.Quantity && (i.Mode == "exchange" || i.DeferredContainerQuantity == 0))
        && d.Items.Select(i => (i.ProductId, i.Mode)).Distinct().Count() == d.Items.Length;
    private static async Task<bool> UnitAccess(Guid id, AppDbContext db, TenantContext ctx, CancellationToken ct) =>
        ctx.CanAccessUnit(id) && await db.Units.AnyAsync(u => u.Id == id, ct);
    private static IQueryable<Order> Visible(AppDbContext db, TenantContext ctx) => db.Orders.Where(o => ctx.AllUnits || ctx.UnitIds.Contains(o.UnitId));
    private static OrderItemResponse ItemResponse(OrderItem i, int? quantity = null, int? deferred = null)
    {
        var q = quantity ?? i.Quantity; var d = deferred ?? i.DeferredContainerQuantity;
        return new(i.Id, i.ProductId, i.ProductName, i.ProductCode, i.ProductVersion, i.Mode, q, d,
            i.Mode == "exchange" ? q - d : 0, i.UnitPrice, i.UnitPrice * q,
            i.Mode == "exchange" ? $"Entregar {q} cheio(s); recolher {q - d} vazio(s); {d} para devolução posterior."
                : i.Mode == "unit" ? $"Entregar {q} unidade(s)."
                : i.Mode == "full_container" ? $"Entregar {q} cheio(s), sem recolher recipiente."
                : $"Entregar {q} vazio(s), sem recolher outro recipiente.");
    }
    private static OrderDeliveryProgressResponse Progress(Order order, IReadOnlyDictionary<Guid, long> delivered)
    {
        var remaining = order.Items.OrderBy(i => i.Position).Select(i => new OrderDeliveryPendingItemResponse(i.Id, i.ProductId, i.ProductName, i.Mode,
            i.Quantity - (int)delivered.GetValueOrDefault(i.Id))).Where(i => i.Quantity > 0).ToArray();
        return new(order.Items.Sum(i => (long)i.Quantity), delivered.Values.Sum(), remaining);
    }

    internal static async Task<Dictionary<Guid, OrderDeliveryProgressResponse>> DeliveryProgress(AppDbContext db, Order[] orders, CancellationToken ct)
    {
        var ids = orders.Select(o => o.Id).ToArray();
        // Aggregate all confirmed trips before pagination, without exposing other drivers' trips.
        var delivered = await db.OrderDispatchItems.AsNoTracking().Where(i => ids.Contains(i.OrderId) && i.DeliveredQuantity.HasValue)
            .GroupBy(i => new { i.OrderId, i.OrderItemId })
            .Select(g => new { g.Key.OrderId, g.Key.OrderItemId, Quantity = g.Sum(i => (long)i.DeliveredQuantity!.Value) }).ToArrayAsync(ct);
        return orders.ToDictionary(o => o.Id, o => Progress(o, delivered.Where(i => i.OrderId == o.Id).ToDictionary(i => i.OrderItemId, i => i.Quantity)));
    }

    internal static OrderResponse Response(Order o, IReadOnlyDictionary<Guid, OrderCargoPendingResponse[]>? pending = null, OrderDispatch[]? dispatches = null,
        OrderDeliveryProgressResponse? deliveryProgress = null)
    {
        var active = (dispatches ?? o.Dispatches.ToArray()).Where(d => d.Status != "withdrawn").OrderBy(d => d.Number).ToArray();
        var deliveries = active.Select(d => new OrderDispatchResponse(d.Id, d.Number,
            new(d.ShiftId, d.DriverName, d.VehicleName, d.VehiclePlate, d.AssignedAt, pending?.GetValueOrDefault(d.Id) ?? []),
            d.Items.OrderBy(i => i.Position).Select(i => ItemResponse(new OrderItem { Id = i.OrderItemId, ProductId = i.ProductId,
                ProductName = i.ProductName, ProductCode = i.ProductCode, ProductVersion = i.ProductVersion, Mode = i.Mode,
                Quantity = i.Quantity, DeferredContainerQuantity = i.DeferredContainerQuantity, UnitPrice = i.UnitPrice })).ToArray(),
            d.Status, d.Version, d.StartedAt, d.DeliveredAt, d.DeliveredAmount, d.PaidAmount, d.PaymentMethod,
            d.Status == "delivered" ? d.Items.Select(i => new DeliveryItemRequest(i.OrderItemId, i.DeliveredQuantity!.Value, i.CollectedQuantity!.Value)).ToArray() : null)).ToArray();
        var shortages = deliveries.SelectMany(d => d.Assignment.PendingCargo ?? []).GroupBy(p => p.ProductId)
            // Physical cargo belongs to a shift and must not be summed across trips.
            .Select(g => new OrderCargoPendingResponse(g.Key, g.First().ProductName, g.Sum(p => p.MissingFull), g.Sum(p => p.MissingEmpty),
                deliveries.Length == 1 ? g.First().InPossessionFull : null, deliveries.Length == 1 ? g.First().InPossessionEmpty : null, g.First().ProductKind)).ToArray();
        var unassigned = o.Items.OrderBy(i => i.Position).Select(i => new OrderUnassignedItemResponse(i.Id, i.ProductId, i.ProductName, i.Mode,
            i.Quantity - (int)active.SelectMany(d => d.Items).Where(d => d.OrderItemId == i.Id).Sum(d => (long)(d.DeliveredQuantity ?? d.Quantity)))).Where(i => i.Quantity > 0).ToArray();
        return new(o.Id, o.Number, o.UnitId, o.CustomerId, o.CustomerName, o.CustomerPhoneNumber,
        o.CustomerAddressId, new(o.Address.Label, new(o.Address.PostalCode, o.Address.Street, o.Address.Number, o.Address.Neighborhood, o.Address.City, o.Address.State), o.Address.Complement, o.Address.Reference),
        o.Source, o.PaymentTiming, o.PaymentMethod, o.AllowPayLaterSnapshot, o.CreditPolicyVersion, o.AllowContainerReturnLaterSnapshot, o.ContainerPolicyVersion,
        o.Notes, o.Status, o.Total, o.Version, o.CreatedAt, o.UpdatedAt, o.CancelledAt, o.CancellationReason,
        o.Items.OrderBy(i => i.Position).Select(i => ItemResponse(i)).ToArray(),
        deliveries.FirstOrDefault()?.Assignment is { } first ? first with { PendingCargo = shortages } : null,
        deliveries, unassigned, DeliveredAmount: active.Sum(d => d.DeliveredAmount), PaidAmount: active.Sum(d => d.PaidAmount),
        DeliveryProgress: deliveryProgress ?? Progress(o, active.Where(d => d.Status == "delivered").SelectMany(d => d.Items)
            .GroupBy(i => i.OrderItemId).ToDictionary(g => g.Key, g => g.Sum(i => (long)(i.DeliveredQuantity ?? 0)))) ,
        Destination: o.DestinationLatitude.HasValue ? new(o.DestinationLatitude.Value, o.DestinationLongitude!.Value,
            o.DestinationProvider!, o.DestinationConfirmedAt!.Value, o.DestinationVersion) : null);
    }

    internal static async Task<OrderResponse> CurrentResponse(Order order, AppDbContext db, CancellationToken ct)
    {
        if (db.Entry(order).State == EntityState.Added) return Response(order) with { Obligations = new(0, 0, 0, 0, 0) };
        var obligations = (await OrderObligations.Query(db).SingleAsync(o => o.OrderId == order.Id, ct)).Response();
        var dispatches = await db.OrderDispatches.AsNoTracking().Where(d => d.OrderId == order.Id && d.Status != "withdrawn").Include(d => d.Items).ToArrayAsync(ct);
        var pending = await OrderCargoAvailability.Pending(db, [order.Id], ct);
        var received = await DeliveryContainerReturns.Received(db, dispatches.Select(d => d.Id).ToArray(), ct);
        var response = Response(order, pending, dispatches);
        return response with { Obligations = obligations,
            Dispatches = response.Dispatches!.Select(d => d with { ContainerReturns = received.GetValueOrDefault(d.Id) ?? [] }).ToArray() };
    }

    private static async Task<IResult> List(Guid unitId, string? status, string? search, string? obligation, Guid? customerId, int? page, int? pageSize, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        if (!await UnitAccess(unitId, db, ctx, ct)) return Results.NotFound();
        var number = page ?? 1; var size = pageSize ?? 20;
        if (!ValidPage(number, size) || status is not (null or "all" or "pending" or "assigned" or "in_delivery" or "delivered" or "cancelled")) return Results.BadRequest();
        if (obligation is not (null or "all" or "payment" or "containers" or "any")) return Results.BadRequest();
        var balances = OrderObligations.Query(db).Where(o => o.UnitId == unitId);
        var summary = await OrderObligations.Summary(balances, ct);
        var query = db.Orders.AsNoTracking().Where(o => o.UnitId == unitId);
        if (obligation is "payment" or "containers" or "any")
        {
            var matching = balances.Where(o => obligation == "payment" ? o.PendingPayment > 0
                : obligation == "containers" ? o.PendingContainers > 0 : o.PendingPayment > 0 || o.PendingContainers > 0).Select(o => o.OrderId);
            query = query.Where(o => matching.Contains(o.Id));
        }
        if (status is "pending" or "assigned" or "in_delivery" or "delivered" or "cancelled") query = query.Where(o => o.Status == status);
        if (customerId.HasValue) query = query.Where(o => o.CustomerId == customerId.Value);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToUpperInvariant(); var digits = Regex.Replace(term, "[^0-9]", "");
            var orderNumber = long.TryParse(term.TrimStart('#'), out var parsed) ? parsed : -1;
            var explicitNumber = term.StartsWith('#');
            query = query.Where(o => o.Number == orderNumber || (!explicitNumber && (o.CustomerName.Contains(term) || (digits.Length > 0 && o.CustomerPhoneNumber.Contains(digits)))));
        }
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(o => o.CreatedAt).ThenByDescending(o => o.Id).Skip((number - 1) * size).Take(size)
            .Include(o => o.Items).Include(o => o.Dispatches.Where(d => d.Status != "withdrawn")).ThenInclude(d => d.Items).AsSplitQuery().ToArrayAsync(ct);
        var pending = await OrderCargoAvailability.Pending(db, rows.Where(o => o.AssignedShiftId.HasValue).Select(o => o.Id).ToArray(), ct);
        var ids = rows.Select(o => o.Id).ToArray();
        var currentBalances = await balances.Where(o => ids.Contains(o.OrderId)).ToDictionaryAsync(o => o.OrderId, ct);
        var items = rows.Select(o => {
            var response = Response(o, pending);
            return new OrderSummary(o.Id, o.Number, o.CustomerName, o.CustomerPhoneNumber, o.Address.Street + ", " + o.Address.Number + " — " + o.Address.City + "/" + o.Address.State,
                o.Status, o.Total, o.PaymentTiming, o.CreatedAt, o.Version, response.Assignment,
                response.Dispatches!.Select(d => new OrderDispatchSummaryResponse(d.Id, d.Number, d.Assignment, d.Status)).ToArray(), response.UnassignedItems!.Sum(i => (long)i.Quantity), response.DeliveryProgress,
                o.CustomerId, currentBalances[o.Id].Response());
        }).ToArray();
        return Results.Ok(new OrderPage(items, total, number, size, summary));
    }
    private static async Task<IResult> Get(Guid orderId, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        var order = await Visible(db, ctx).AsNoTracking().Include(o => o.Items).SingleOrDefaultAsync(o => o.Id == orderId, ct);
        return order is null ? Results.NotFound() : Results.Ok(await CurrentResponse(order, db, ct));
    }
    private static async Task<IResult> Events(Guid orderId, int? page, int? pageSize, bool? summaryOnly, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        if (!await Visible(db, ctx).AnyAsync(o => o.Id == orderId, ct)) return Results.NotFound();
        var number = page ?? 1; var size = pageSize ?? 20;
        if (!ValidPage(number, size)) return Results.BadRequest();
        var query = db.OrderEvents.AsNoTracking().Where(e => e.OrderId == orderId);
        var total = await query.CountAsync(ct);
        if (summaryOnly == true)
        {
            var summaries = await query.OrderByDescending(e => e.Version).Skip((number - 1) * size).Take(size)
                .Select(e => new OrderEventSummaryResponse(e.Id, e.Kind, e.Version, e.ActorName, e.OccurredAt, e.Reason)).ToArrayAsync(ct);
            return Results.Ok(new OrderEventSummaryPage(summaries, total, number, size));
        }
        var events = await query.OrderByDescending(e => e.Version).Skip((number - 1) * size).Take(size).ToArrayAsync(ct);
        return Results.Ok(new OrderEventPage(events.Select(e => new OrderEventResponse(e.Id, e.Kind, e.Version, e.ActorName, e.OccurredAt, JsonSerializer.Deserialize<OrderResponse>(e.SnapshotJson, Json)!, e.Reason)).ToArray(), total, number, size));
    }
    internal static async Task<IResult?> Replay(Guid operationId, Guid orderId, string hash, AppDbContext db, CancellationToken ct)
    {
        var previous = await db.OrderEvents.AsNoTracking().SingleOrDefaultAsync(e => e.Id == operationId, ct);
        if (previous is null) return null;
        return previous.OrderId == orderId && previous.RequestHash == hash
            ? Results.Ok(JsonSerializer.Deserialize<OrderResponse>(previous.SnapshotJson, Json)) : Conflict("order_operation_conflict");
    }
    private static async Task<(Order? Value, IResult? Error)> Prepare(Guid id, OrderDetailsRequest d, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        if (!ctx.CanAccessUnit(d.UnitId)) return (null, Results.NotFound());
        var unit = await db.Units.FromSqlInterpolated($"SELECT * FROM units WHERE id = {d.UnitId} FOR SHARE").SingleOrDefaultAsync(ct);
        if (unit is null) return (null, Results.NotFound());
        if (!unit.IsActive) return (null, Conflict("order_unit_inactive"));
        var customer = await db.Customers.FromSqlInterpolated($"SELECT * FROM customers WHERE id = {d.CustomerId} FOR SHARE").SingleOrDefaultAsync(ct);
        if (customer is null) return (null, Results.NotFound());
        if (!customer.IsActive) return (null, Conflict("order_customer_inactive"));
        if (d.PaymentTiming == "later" && !customer.AllowPayLater) return (null, Conflict("order_credit_not_authorized"));
        if (d.Items.Any(i => i.DeferredContainerQuantity > 0) && !customer.AllowContainerReturnLater) return (null, Conflict("order_containers_not_authorized"));
        var address = await db.CustomerAddresses.FromSqlInterpolated($"SELECT * FROM customer_addresses WHERE id = {d.CustomerAddressId} FOR SHARE")
            .SingleOrDefaultAsync(a => a.CustomerId == customer.Id && a.IsActive, ct);
        if (address is null) return (null, Results.NotFound());
        var order = new Order { TenantId = ctx.TenantId!.Value, Id = id, UnitId = d.UnitId, CustomerId = customer.Id, CustomerAddressId = address.Id,
            CustomerName = customer.Name, CustomerPhoneNumber = customer.PhoneNumber, Source = d.Source, PaymentTiming = d.PaymentTiming, PaymentMethod = d.PaymentMethod,
            Notes = d.Notes, AllowPayLaterSnapshot = customer.AllowPayLater, CreditPolicyVersion = customer.CreditPolicyVersion,
            AllowContainerReturnLaterSnapshot = customer.AllowContainerReturnLater, ContainerPolicyVersion = customer.ContainerPolicyVersion,
            DestinationLatitude = address.Latitude, DestinationLongitude = address.Longitude, DestinationProvider = address.LocationProvider,
            DestinationConfirmedAt = address.LocationConfirmedAt, DestinationVersion = address.Latitude.HasValue ? 1 : 0,
            Address = new() { Label = address.Label, PostalCode = address.PostalCode, Street = address.Street, Number = address.Number, Neighborhood = address.Neighborhood,
                City = address.City, State = address.State, Complement = address.Complement, Reference = address.Reference } };
        // Stable lock order protects the prices/versions being agreed and avoids deadlocks between multi-item orders.
        var products = new Dictionary<Guid, OnEntrega.Domain.Catalog.Product>();
        foreach (var productId in d.Items.Select(i => i.ProductId).Distinct().Order())
        {
            var product = await db.Products.FromSqlInterpolated($"SELECT * FROM catalog_products WHERE id = {productId} FOR SHARE").SingleOrDefaultAsync(ct);
            if (product is null) return (null, Results.NotFound()); products.Add(productId, product);
        }
        foreach (var (item, position) in d.Items.Select((item, position) => (item, position)))
        {
            var product = products[item.ProductId];
            if (!product.IsActive || product.Version != item.ExpectedProductVersion) return (null, Conflict("order_catalog_changed"));
            if ((product.Kind == "standard") != (item.Mode == "unit")) return (null, Conflict("order_product_mode_invalid"));
            var price = item.Mode switch { "unit" => product.UnitPrice, "exchange" => product.ExchangePrice, "full_container" => product.FullContainerPrice, _ => product.EmptyContainerPrice };
            if (!price.HasValue) return (null, Conflict("order_catalog_changed"));
            var line = new OrderItem { TenantId = order.TenantId, OrderId = order.Id, Position = position, ProductId = product.Id, ProductName = product.Name,
                ProductCode = product.Code, ProductVersion = product.Version, Mode = item.Mode, Quantity = item.Quantity, DeferredContainerQuantity = item.DeferredContainerQuantity,
                UnitPrice = price.Value, LineTotal = price.Value * item.Quantity };
            order.Items.Add(line); order.Total += line.LineTotal;
        }
        if (order.Total > 9999999999.99m) return (null, Results.Problem(statusCode: 400, title: "O total do pedido excede o limite de valor permitido."));
        order.CreatedAt = order.UpdatedAt = Now();
        return (order, null);
    }
    internal static async Task<IResult?> Save(Order order, Guid operationId, string kind, string hash, AppDbContext db, TenantContext ctx, CancellationToken ct, string? reason = null)
    {
        var actor = await (from m in db.Memberships join user in db.Users on m.UserId equals user.Id where m.Id == ctx.MembershipId
            select m.DisplayName ?? user.Name ?? user.UserName!).SingleAsync(ct);
        try
        {
            // Persist the assignment within the request transaction before calculating the historical allocation.
            // A failure in either step rolls back order, shift, event and audit together.
            if (order.AssignedShiftId.HasValue) await db.SaveChangesAsync(ct);
            var snapshot = await CurrentResponse(order, db, ct);
            db.OrderEvents.Add(new OrderEvent { TenantId = order.TenantId, Id = operationId, OrderId = order.Id, Kind = kind, Version = order.Version, Reason = reason,
                ActorMembershipId = ctx.MembershipId!.Value, ActorName = actor, RequestHash = hash, SnapshotJson = JsonSerializer.Serialize(snapshot, Json), OccurredAt = order.UpdatedAt });
            db.AuditEvents.Add(new AuditEvent { TenantId = order.TenantId, ActorUserId = ctx.UserId!.Value, EntityId = order.Id, Action = "order." + kind });
            await db.SaveChangesAsync(ct); return null;
        }
        catch (DbUpdateConcurrencyException) { return Conflict("order_version_conflict"); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) { return Conflict("order_operation_conflict"); }
    }
    private static async Task<IResult> Create(CreateOrderRequest request, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        if (request.OperationId == Guid.Empty || request.Details is null) return Results.BadRequest();
        request = request with { Details = Normalize(request.Details) };
        if (!ValidDetails(request.Details)) return Results.Problem(statusCode: 400, title: "Confira os dados e informe de 1 a 50 itens, sem repetir produto e modalidade.");
        if (!await UnitAccess(request.Details.UnitId, db, ctx, ct)) return Results.NotFound();
        // Serialize numbering without blocking the tenant FK checks of concurrent customer/catalog audit writes.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM tenants WHERE id = {ctx.TenantId!.Value} FOR NO KEY UPDATE", ct);
        var hash = Hash(request);
        if (await Replay(request.OperationId, request.OperationId, hash, db, ct) is { } replay) return replay;
        var prepared = await Prepare(request.OperationId, request.Details, db, ctx, ct);
        if (prepared.Error is not null) return prepared.Error;
        var order = prepared.Value!;
        var last = await db.Orders.MaxAsync(o => (long?)o.Number, ct) ?? 0;
        if (last == long.MaxValue) return Results.Problem(statusCode: 400, title: "A numeração de pedidos atingiu seu limite.");
        order.Number = last + 1; db.Orders.Add(order);
        if (await Save(order, request.OperationId, "created", hash, db, ctx, ct) is { } error) return error;
        return Results.Created($"/api/v1/tenants/{order.TenantId}/orders/{order.Id}", Response(order));
    }
    private static async Task<Order?> Lock(Guid orderId, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        if (!await Visible(db, ctx).AnyAsync(o => o.Id == orderId, ct)) return null;
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM orders WHERE tenant_id = {ctx.TenantId!.Value} AND id = {orderId} FOR UPDATE", ct);
        return await db.Orders.Include(o => o.Items).SingleAsync(o => o.Id == orderId, ct);
    }
    private static async Task<IResult> Update(Guid orderId, UpdateOrderRequest request, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        if (request.OperationId == Guid.Empty || request.Details is null || !Valid(request)) return Results.BadRequest();
        request = request with { Details = Normalize(request.Details) };
        if (!ValidDetails(request.Details)) return Results.Problem(statusCode: 400, title: "Confira os itens e dados do pedido.");
        var order = await Lock(orderId, db, ctx, ct); if (order is null) return Results.NotFound();
        var hash = Hash(new { orderId, Request = request });
        if (await Replay(request.OperationId, orderId, hash, db, ct) is { } replay) return replay;
        if (order.Version != request.ExpectedVersion) return Conflict("order_version_conflict");
        if (order.Status != "pending") return Conflict("order_not_pending");
        if (request.Details.UnitId != order.UnitId) return Results.Problem(statusCode: 400, title: "A filial de origem do pedido não pode ser alterada.");
        var prepared = await Prepare(orderId, request.Details, db, ctx, ct); if (prepared.Error is not null) return prepared.Error;
        var replacement = prepared.Value!; replacement.Number = order.Number; replacement.CreatedAt = order.CreatedAt; replacement.Version = order.Version + 1;
        // A confirmed point belongs to the address snapshot, never to a later edited address.
        var sameAddress = order.CustomerId == replacement.CustomerId && order.CustomerAddressId == replacement.CustomerAddressId
            && (order.Address.PostalCode, order.Address.Street, order.Address.Number, order.Address.Neighborhood, order.Address.City, order.Address.State)
                == (replacement.Address.PostalCode, replacement.Address.Street, replacement.Address.Number, replacement.Address.Neighborhood, replacement.Address.City, replacement.Address.State);
        replacement.DestinationVersion = order.DestinationVersion + (sameAddress ? 0 : 1);
        if (sameAddress)
        {
            replacement.DestinationLatitude = order.DestinationLatitude; replacement.DestinationLongitude = order.DestinationLongitude;
            replacement.DestinationProvider = order.DestinationProvider; replacement.DestinationConfirmedAt = order.DestinationConfirmedAt;
        }
        db.Entry(order).CurrentValues.SetValues(replacement); db.Entry(order.Address).CurrentValues.SetValues(replacement.Address);
        db.OrderItems.RemoveRange(order.Items); order.Items.Clear(); order.Items.AddRange(replacement.Items); db.OrderItems.AddRange(replacement.Items);
        if (await Save(order, request.OperationId, "updated", hash, db, ctx, ct) is { } error) return error;
        return Results.Ok(Response(order));
    }
    private static async Task<IResult> Cancel(Guid orderId, CancelOrderRequest request, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        request = request with { Reason = RegistrationText.Upper(request.Reason) };
        if (request.OperationId == Guid.Empty || !Valid(request)) return Results.BadRequest();
        var order = await Lock(orderId, db, ctx, ct); if (order is null) return Results.NotFound();
        var hash = Hash(new { orderId, Request = request });
        if (await Replay(request.OperationId, orderId, hash, db, ct) is { } replay) return replay;
        if (order.Version != request.ExpectedVersion) return Conflict("order_version_conflict");
        if (order.Status != "pending") return Conflict("order_not_pending");
        order.Status = "cancelled"; order.CancellationReason = request.Reason; order.CancelledAt = order.UpdatedAt = Now(); order.Version++;
        if (await Save(order, request.OperationId, "cancelled", hash, db, ctx, ct) is { } error) return error;
        return Results.Ok(Response(order));
    }
}
