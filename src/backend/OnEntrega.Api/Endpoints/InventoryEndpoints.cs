using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnEntrega.Api.Tenancy;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Domain.Access;
using OnEntrega.Domain.Inventory;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Endpoints;

public static class InventoryEndpoints
{
    public static void MapInventoryEndpoints(this RouteGroupBuilder tenant)
    {
        tenant.MapGet("/inventory/balances", ListBalances).AddEndpointFilter(new PermissionFilter(Permissions.InventoryRead));
        tenant.MapGet("/inventory/balances/{productId:guid}", GetBalance).AddEndpointFilter(new PermissionFilter(Permissions.InventoryRead));
        tenant.MapGet("/inventory/movements", ListMovements).AddEndpointFilter(new PermissionFilter(Permissions.InventoryRead));
        tenant.MapPost("/inventory/movements", CreateMovement).AddEndpointFilter(new PermissionFilter(Permissions.InventoryManage));
    }
    private static async Task<bool> AccessibleUnit(Guid unitId, AppDbContext db, TenantContext ctx, CancellationToken ct) =>
        ctx.CanAccessUnit(unitId) && await db.Units.AnyAsync(u => u.Id == unitId, ct);
    private static bool PageIsValid(int page, int size) => page >= 1 && size is >= 1 and <= 100 && page <= int.MaxValue / size;
    private static async Task<StockBalanceResponse> Balance(Guid unitId, Guid productId, AppDbContext db, CancellationToken ct)
    {
        var product = await db.Products.AsNoTracking().SingleAsync(p => p.Id == productId, ct);
        var balance = await db.UnitStockBalances.AsNoTracking().SingleOrDefaultAsync(b => b.UnitId == unitId && b.ProductId == productId, ct);
        return new(product.Id, product.Code, product.Name, product.IsActive, balance?.FullQuantity ?? 0, balance?.EmptyQuantity ?? 0, balance?.Version ?? 0, product.Kind);
    }
    private static async Task<IResult> GetBalance(Guid unitId, Guid productId, AppDbContext db, TenantContext ctx, CancellationToken ct) =>
        !await AccessibleUnit(unitId, db, ctx, ct) || !await db.Products.AnyAsync(p => p.Id == productId, ct)
            ? Results.NotFound() : Results.Ok(await Balance(unitId, productId, db, ct));
    private static async Task<IResult> ListBalances(Guid unitId, string? search, int? page, int? pageSize, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        if (!await AccessibleUnit(unitId, db, ctx, ct)) return Results.NotFound();
        var number = page ?? 1; var size = pageSize ?? 20;
        if (!PageIsValid(number, size)) return Results.BadRequest();
        var query = db.Products.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search)) { var term = search.Trim().ToUpperInvariant(); query = query.Where(p => p.Name.Contains(term) || p.Code.Contains(term)); }
        var total = await query.CountAsync(ct);
        var rows = await (from product in query.OrderBy(p => p.Name).ThenBy(p => p.Id).Skip((number - 1) * size).Take(size)
            join balance in db.UnitStockBalances.AsNoTracking().Where(b => b.UnitId == unitId) on product.Id equals balance.ProductId into balances
            from balance in balances.DefaultIfEmpty()
            orderby product.Name, product.Id
            select new { Product = product, Balance = balance }).ToArrayAsync(ct);
        return Results.Ok(new StockBalancePage(rows.Select(r => new StockBalanceResponse(r.Product.Id, r.Product.Code, r.Product.Name, r.Product.IsActive,
            r.Balance?.FullQuantity ?? 0, r.Balance?.EmptyQuantity ?? 0, r.Balance?.Version ?? 0, r.Product.Kind)).ToArray(), total, number, size));
    }
    private static async Task<StockMovementResponse> Response(UnitStockMovement m, AppDbContext db, CancellationToken ct)
    {
        var product = await db.Products.SingleAsync(p => p.Id == m.ProductId, ct);
        var actor = await (from member in db.Memberships join user in db.Users on member.UserId equals user.Id
            where member.Id == m.ActorMembershipId select member.DisplayName ?? user.Name ?? user.UserName!).SingleAsync(ct);
        return new(m.Id, m.UnitId, m.ProductId, product.Name, m.Kind, m.FullDelta, m.EmptyDelta, m.FullAfter, m.EmptyAfter, m.Reason, actor, m.OccurredAt, product.Kind);
    }
    private static async Task<IResult> ListMovements(Guid unitId, Guid? productId, int? page, int? pageSize, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        if (!await AccessibleUnit(unitId, db, ctx, ct)) return Results.NotFound();
        if (productId.HasValue && !await db.Products.AnyAsync(p => p.Id == productId, ct)) return Results.NotFound();
        var number = page ?? 1; var size = pageSize ?? 20;
        if (!PageIsValid(number, size)) return Results.BadRequest();
        var query = db.UnitStockMovements.AsNoTracking().Where(m => m.UnitId == unitId);
        if (productId.HasValue) query = query.Where(m => m.ProductId == productId);
        var total = await query.CountAsync(ct);
        var rows = await (from movement in query.OrderByDescending(m => m.OccurredAt).ThenByDescending(m => m.Id).Skip((number - 1) * size).Take(size)
            join product in db.Products on movement.ProductId equals product.Id
            join member in db.Memberships on movement.ActorMembershipId equals member.Id
            join user in db.Users on member.UserId equals user.Id
            orderby movement.OccurredAt descending, movement.Id descending
            select new { Movement = movement, ProductName = product.Name, ProductKind = product.Kind, ActorName = member.DisplayName ?? user.Name ?? user.UserName! }).ToArrayAsync(ct);
        return Results.Ok(new StockMovementPage(rows.Select(r => new StockMovementResponse(r.Movement.Id, r.Movement.UnitId, r.Movement.ProductId, r.ProductName,
            r.Movement.Kind, r.Movement.FullDelta, r.Movement.EmptyDelta, r.Movement.FullAfter, r.Movement.EmptyAfter, r.Movement.Reason, r.ActorName, r.Movement.OccurredAt, r.ProductKind)).ToArray(), total, number, size));
    }
    private static async Task<IResult> CreateMovement(CreateStockMovementRequest request, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        request = request with { Reason = RegistrationText.Upper(request.Reason) };
        var errors = new List<ValidationResult>(); Validator.TryValidateObject(request, new ValidationContext(request), errors, true);
        if (errors.Count > 0 || request.OperationId == Guid.Empty || (request.Kind != "count" && request.FullQuantity == 0 && request.EmptyQuantity == 0))
            return Results.Problem(statusCode: 400, title: "Informe o tipo, quantidades inteiras e um motivo com pelo menos três caracteres.");
        if (!ctx.CanAccessUnit(request.UnitId)) return Results.NotFound();
        // The unit row also serializes first writes, when the product has no balance row yet.
        var unit = await db.Units.FromSqlInterpolated($"SELECT * FROM units WHERE id = {request.UnitId} FOR UPDATE").SingleOrDefaultAsync(ct);
        var product = await db.Products.SingleOrDefaultAsync(p => p.Id == request.ProductId, ct);
        if (unit is null || product is null) return Results.NotFound();
        if (product.Kind == "standard" && request.EmptyQuantity != 0) return Results.Problem(statusCode: 400, title: "Produtos comuns não possuem recipientes vazios.");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request))));
        var previous = await db.UnitStockMovements.AsNoTracking().SingleOrDefaultAsync(m => m.Id == request.OperationId, ct);
        if (previous is not null)
            return previous.RequestHash == hash ? Results.Ok(await Response(previous, db, ct)) : Results.Conflict(new { code = "stock_operation_conflict" });
        if (!unit.IsActive) return Results.Conflict(new { code = "stock_unit_inactive" });
        var balance = await db.UnitStockBalances.SingleOrDefaultAsync(b => b.UnitId == request.UnitId && b.ProductId == request.ProductId, ct);
        if ((balance?.Version ?? 0) != request.ExpectedVersion) return Results.Conflict(new { code = "stock_version_conflict" });
        var full = balance?.FullQuantity ?? 0; var empty = balance?.EmptyQuantity ?? 0;
        var afterFull = request.Kind == "count" ? request.FullQuantity : (long)full + (request.Kind == "entry" ? 1 : -1) * (long)request.FullQuantity;
        var afterEmpty = request.Kind == "count" ? request.EmptyQuantity : (long)empty + (request.Kind == "entry" ? 1 : -1) * (long)request.EmptyQuantity;
        if (afterFull < 0 || afterEmpty < 0) return Results.Conflict(new { code = "stock_insufficient" });
        if (afterFull > int.MaxValue || afterEmpty > int.MaxValue) return Results.Problem(statusCode: 400, title: "A quantidade excede o limite do cadastro de estoque.");
        if (balance is null) { balance = new UnitStockBalance { TenantId = ctx.TenantId!.Value, UnitId = request.UnitId, ProductId = request.ProductId }; db.UnitStockBalances.Add(balance); }
        balance.FullQuantity = (int)afterFull; balance.EmptyQuantity = (int)afterEmpty; balance.Version++;
        var movement = new UnitStockMovement { TenantId = ctx.TenantId!.Value, Id = request.OperationId, UnitId = request.UnitId, ProductId = request.ProductId,
            Kind = request.Kind, FullDelta = balance.FullQuantity - full, EmptyDelta = balance.EmptyQuantity - empty,
            FullAfter = balance.FullQuantity, EmptyAfter = balance.EmptyQuantity, Reason = request.Reason, RequestHash = hash, ActorMembershipId = ctx.MembershipId!.Value };
        db.UnitStockMovements.Add(movement);
        db.AuditEvents.Add(new AuditEvent { TenantId = movement.TenantId, ActorUserId = ctx.UserId!.Value, EntityId = movement.Id, Action = "stock." + request.Kind });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "PK_unit_stock_movements" })
        { return Results.Conflict(new { code = "stock_operation_conflict" }); }
        return Results.Created($"/api/v1/tenants/{movement.TenantId}/inventory/movements?unitId={movement.UnitId}", await Response(movement, db, ct));
    }
}
