using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnEntrega.Api.Tenancy;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Domain.Access;
using OnEntrega.Domain.Catalog;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Endpoints;

public static class CatalogEndpoints
{
    public static void MapCatalogEndpoints(this RouteGroupBuilder tenant)
    {
        tenant.MapGet("/products", ListProducts).AddEndpointFilter(new PermissionFilter(Permissions.CatalogRead));
        tenant.MapGet("/products/{productId:guid}", GetProduct).AddEndpointFilter(new PermissionFilter(Permissions.CatalogRead));
        tenant.MapPost("/products", CreateProduct).AddEndpointFilter(new PermissionFilter(Permissions.CatalogManage));
        tenant.MapPut("/products/{productId:guid}", UpdateProduct).AddEndpointFilter(new PermissionFilter(Permissions.CatalogManage));
    }
    private static ProductResponse Response(Product p) => new(p.Id, p.Code, p.Name,
        p.ExchangePrice, p.FullContainerPrice, p.EmptyContainerPrice, p.IsActive, p.Version, p.Kind, p.UnitPrice);
    private static async Task<IResult> ListProducts(string? search, bool? isActive, int? page, int? pageSize, AppDbContext db, CancellationToken ct)
    {
        var number = page ?? 1; var size = pageSize ?? 20;
        if (number < 1 || size is < 1 or > 100 || number > int.MaxValue / size)
            return Results.Problem(statusCode: 400, title: "Informe uma página válida e até 100 produtos por página.");
        var query = db.Products.AsNoTracking();
        if (isActive.HasValue) query = query.Where(p => p.IsActive == isActive.Value);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToUpperInvariant();
            query = query.Where(p => p.Name.Contains(term) || p.Code.Contains(term));
        }
        var total = await query.CountAsync(ct);
        var products = await query.OrderBy(p => p.Name).ThenBy(p => p.Id).Skip((number - 1) * size).Take(size).ToArrayAsync(ct);
        return Results.Ok(new ProductPage(products.Select(Response).ToArray(), total, number, size));
    }
    private static async Task<IResult> GetProduct(Guid productId, AppDbContext db, CancellationToken ct)
    {
        var product = await db.Products.AsNoTracking().SingleOrDefaultAsync(p => p.Id == productId, ct);
        return product is null ? Results.NotFound() : Results.Ok(Response(product));
    }
    private static async Task<IResult> CreateProduct(CreateProductRequest request, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        if (!ctx.AllUnits) return Results.Forbid();
        request = request with { Code = RegistrationText.Upper(request.Code), Name = RegistrationText.Upper(request.Name) };
        if (ValidateProduct(request, request.Kind, request.IsActive, request.UnitPrice, request.ExchangePrice, request.FullContainerPrice, request.EmptyContainerPrice) is { } error) return error;
        if (await db.Products.AnyAsync(p => p.Code == request.Code, ct)) return Duplicate();
        var product = new Product { TenantId = ctx.TenantId!.Value, Code = request.Code, Name = request.Name,
            ExchangePrice = request.ExchangePrice, FullContainerPrice = request.FullContainerPrice,
            EmptyContainerPrice = request.EmptyContainerPrice, IsActive = request.IsActive, Kind = request.Kind, UnitPrice = request.UnitPrice };
        db.Products.Add(product); Audit(db, ctx, product.Id, "product.created");
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (Unique(ex)) { return Duplicate(); }
        return Results.Created($"/api/v1/tenants/{product.TenantId}/products/{product.Id}", Response(product));
    }
    private static async Task<IResult> UpdateProduct(Guid productId, UpdateProductRequest request, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        if (!ctx.AllUnits) return Results.Forbid();
        request = request with { Code = RegistrationText.Upper(request.Code), Name = RegistrationText.Upper(request.Name) };
        if (ValidateProduct(request, request.Kind, request.IsActive, request.UnitPrice, request.ExchangePrice, request.FullContainerPrice, request.EmptyContainerPrice) is { } error) return error;
        var product = await db.Products.SingleOrDefaultAsync(p => p.Id == productId, ct);
        if (product is null) return Results.NotFound();
        if (product.Version != request.ExpectedVersion) return Conflict();
        if (product.Kind != request.Kind) return Results.Problem(statusCode: 409, title: "O tipo do produto é definido no cadastro e não pode ser alterado. Cadastre outro produto para usar um tipo diferente.");
        if (await db.Products.AnyAsync(p => p.Id != productId && p.Code == request.Code, ct)) return Duplicate();
        product.Code = request.Code; product.Name = request.Name; product.ExchangePrice = request.ExchangePrice;
        product.FullContainerPrice = request.FullContainerPrice; product.EmptyContainerPrice = request.EmptyContainerPrice;
        product.UnitPrice = request.UnitPrice;
        product.IsActive = request.IsActive; product.Version++;
        Audit(db, ctx, product.Id, "product.updated");
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(); }
        catch (DbUpdateException ex) when (Unique(ex)) { return Duplicate(); }
        return Results.Ok(Response(product));
    }
    private static IResult? ValidateProduct(object request, string kind, bool active, decimal? unitPrice, params decimal?[] containerPrices)
    {
        var errors = new List<ValidationResult>(); Validator.TryValidateObject(request, new ValidationContext(request), errors, true);
        if (errors.Count > 0) return Results.ValidationProblem(errors.SelectMany(e => e.MemberNames.Select(name => (name, e.ErrorMessage)))
            .GroupBy(e => e.name).ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage ?? "Valor inválido.").ToArray()));
        if (kind is not ("container" or "standard") || (kind == "standard" ? containerPrices.Any(p => p.HasValue) : unitPrice.HasValue))
            return Results.Problem(statusCode: 400, title: "Informe somente os preços correspondentes ao tipo do produto.");
        var prices = kind == "standard" ? new[] { unitPrice } : containerPrices;
        if (prices.Any(p => p.HasValue && (p.Value < 0.01m || p.Value > 9999999999.99m || p.Value != decimal.Round(p.Value, 2))))
            return Results.Problem(statusCode: 400, title: "Cada modalidade habilitada precisa de um preço maior que zero, com até duas casas decimais.");
        return active && prices.All(p => !p.HasValue)
            ? Results.Problem(statusCode: 400, title: "Habilite e informe o preço de pelo menos uma modalidade para ativar o produto.") : null;
    }
    private static IResult Duplicate() => Results.Conflict(new { code = "product_code_exists" });
    private static IResult Conflict() => Results.Conflict(new { code = "product_version_conflict" });
    private static bool Unique(DbUpdateException ex) => ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
    private static void Audit(AppDbContext db, TenantContext ctx, Guid entityId, string action) =>
        db.AuditEvents.Add(new AuditEvent { TenantId = ctx.TenantId!.Value, ActorUserId = ctx.UserId!.Value, EntityId = entityId, Action = action });
}
