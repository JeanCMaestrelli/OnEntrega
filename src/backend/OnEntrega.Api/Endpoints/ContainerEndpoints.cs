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
using OnEntrega.Domain.Customers;
using OnEntrega.Domain.Inventory;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Endpoints;

public static class ContainerEndpoints
{
    public static void MapContainerEndpoints(this RouteGroupBuilder tenant)
    {
        var ledger = tenant.MapGroup("/customers/{customerId:guid}/containers");
        ledger.MapGet("", List).AddEndpointFilter(new PermissionFilter(Permissions.CustomerContainersRead));
        ledger.MapGet("/history", History).AddEndpointFilter(new PermissionFilter(Permissions.CustomerContainersRead));
        ledger.MapPost("", Create).AddEndpointFilter(new PermissionFilter(Permissions.CustomerContainersManage));
        ledger.MapPost("/{debtId:guid}/returns", Return).AddEndpointFilter(new PermissionFilter(Permissions.CustomerContainersManage))
            .AddEndpointFilter(new PermissionFilter(Permissions.InventoryManage));
    }

    private static bool ValidPage(int page, int size) => page > 0 && size is >= 1 and <= 100 && page <= int.MaxValue / size;
    private static bool Valid(object request, Guid operationId)
    {
        var errors = new List<ValidationResult>();
        return operationId != Guid.Empty && Validator.TryValidateObject(request, new ValidationContext(request), errors, true);
    }
    private static IResult Conflict(string code) => Results.Conflict(new { code });
    private static string Hash(object request) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request))));
    private static async Task<bool> Accessible(Guid customerId, Guid unitId, AppDbContext db, TenantContext ctx, CancellationToken ct) =>
        ctx.CanAccessUnit(unitId) && await db.Units.AnyAsync(u => u.Id == unitId, ct) && await db.Customers.AnyAsync(c => c.Id == customerId, ct);

    private static async Task<IResult> List(Guid customerId, Guid unitId, Guid? orderId, string? status, int? page, int? pageSize, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        if (!await Accessible(customerId, unitId, db, ctx, ct)) return Results.NotFound();
        var number = page ?? 1; var size = pageSize ?? 20;
        if (!ValidPage(number, size) || status is not (null or "all" or "pending" or "partial" or "returned")) return Results.BadRequest();
        var source = db.ContainerDebts.AsNoTracking().Where(d => d.CustomerId == customerId && d.UnitId == unitId);
        if (orderId.HasValue) source = source.Where(d => db.OrderDispatches.Any(s => s.Id == d.DispatchId && s.OrderId == orderId));
        var totals = await (from debt in source join product in db.Products on debt.ProductId equals product.Id
            group debt by new { product.Id, product.Name } into g
            select new { ProductId = g.Key.Id, ProductName = g.Key.Name, Quantity = g.Sum(d => (long)d.Quantity), ReturnedQuantity = g.Sum(d => (long)d.ReturnedQuantity), PendingQuantity = g.Sum(d => (long)d.Quantity - d.ReturnedQuantity) })
            .OrderBy(b => b.ProductName).ThenBy(b => b.ProductId).ToArrayAsync(ct);
        var query = status switch
        {
            "pending" => source.Where(d => d.ReturnedQuantity < d.Quantity),
            "partial" => source.Where(d => d.ReturnedQuantity > 0 && d.ReturnedQuantity < d.Quantity),
            "returned" => source.Where(d => d.ReturnedQuantity == d.Quantity),
            _ => source
        };
        var total = await query.CountAsync(ct);
        var rows = await (from debt in query join product in db.Products on debt.ProductId equals product.Id
            orderby debt.CreatedAt descending, debt.Id descending
            select new ContainerDebtResponse(debt.Id, product.Id, product.Name, product.Code, debt.Quantity, debt.ReturnedQuantity, debt.Quantity - debt.ReturnedQuantity,
                debt.ReturnedQuantity == 0 ? "pending" : debt.ReturnedQuantity == debt.Quantity ? "returned" : "partial", debt.Version, debt.Reference, debt.CreatedAt))
            .Skip((number - 1) * size).Take(size).ToArrayAsync(ct);
        return Results.Ok(new ContainerDebtPage(rows, total, number, size, totals.Select(b => new ContainerBalanceResponse(b.ProductId, b.ProductName, b.Quantity, b.ReturnedQuantity, b.PendingQuantity)).ToArray()));
    }
    private static IQueryable<ContainerEntryResponse> Entries(AppDbContext db, Guid customerId, Guid unitId, Guid? debtId = null, Guid? orderId = null) =>
        from entry in db.ContainerLedgerEntries.AsNoTracking()
        join debt in db.ContainerDebts.AsNoTracking() on entry.DebtId equals debt.Id
        join product in db.Products.AsNoTracking() on debt.ProductId equals product.Id
        where debt.CustomerId == customerId && debt.UnitId == unitId && (!debtId.HasValue || debt.Id == debtId.Value)
            && (!orderId.HasValue || db.OrderDispatches.Any(s => s.Id == debt.DispatchId && s.OrderId == orderId))
        orderby entry.OccurredAt descending, entry.Id descending
        select new ContainerEntryResponse(entry.Id, debt.Id, product.Id, product.Name, entry.Kind, entry.Quantity, entry.PendingAfter, entry.Reason, debt.Reference, entry.ActorName, entry.OccurredAt, entry.StockMovementId);
    private static async Task<IResult> History(Guid customerId, Guid unitId, Guid? debtId, Guid? orderId, int? page, int? pageSize, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        if (!await Accessible(customerId, unitId, db, ctx, ct)) return Results.NotFound();
        var number = page ?? 1; var size = pageSize ?? 20;
        if (!ValidPage(number, size)) return Results.BadRequest();
        var query = Entries(db, customerId, unitId, debtId, orderId);
        return Results.Ok(new ContainerEntryPage(await query.Skip((number - 1) * size).Take(size).ToArrayAsync(ct), await query.CountAsync(ct), number, size));
    }
    private static async Task<ContainerEntryResponse> Response(ContainerLedgerEntry entry, ContainerDebt debt, AppDbContext db, CancellationToken ct) =>
        new(entry.Id, debt.Id, debt.ProductId, await db.Products.Where(p => p.Id == debt.ProductId).Select(p => p.Name).SingleAsync(ct), entry.Kind,
            entry.Quantity, entry.PendingAfter, entry.Reason, debt.Reference, entry.ActorName, entry.OccurredAt, entry.StockMovementId);
    private static async Task<string> Actor(AppDbContext db, TenantContext ctx, CancellationToken ct) =>
        await (from member in db.Memberships join user in db.Users on member.UserId equals user.Id where member.Id == ctx.MembershipId
            select member.DisplayName ?? user.Name ?? user.UserName!).SingleAsync(ct);
    private static async Task<IResult?> Replay(Guid operationId, string hash, Guid customerId, Guid unitId, AppDbContext db, CancellationToken ct)
    {
        var entry = await db.ContainerLedgerEntries.AsNoTracking().SingleOrDefaultAsync(e => e.Id == operationId, ct);
        if (entry is null) return null;
        if (entry.RequestHash != hash) return Conflict("container_operation_conflict");
        var debt = await db.ContainerDebts.AsNoTracking().SingleAsync(d => d.Id == entry.DebtId, ct);
        return debt.CustomerId == customerId && debt.UnitId == unitId ? Results.Ok(await Response(entry, debt, db, ct)) : Conflict("container_operation_conflict");
    }
    private static async Task<bool> Save(AppDbContext db, CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); return true; }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) { return false; }
    }
    private static void Audit(AppDbContext db, TenantContext ctx, Guid id, string action) =>
        db.AuditEvents.Add(new AuditEvent { TenantId = ctx.TenantId!.Value, ActorUserId = ctx.UserId!.Value, EntityId = id, Action = action });

    private static async Task<IResult> Create(Guid customerId, CreateContainerDebtRequest request, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        request = request with { Reason = RegistrationText.Upper(request.Reason), Reference = string.IsNullOrWhiteSpace(request.Reference) ? null : RegistrationText.Upper(request.Reference) };
        if (!Valid(request, request.OperationId)) return Results.Problem(statusCode: 400, title: "Informe produto, quantidade inteira positiva e um motivo com pelo menos três caracteres.");
        if (!await Accessible(customerId, request.UnitId, db, ctx, ct)) return Results.NotFound();
        var unit = await db.Units.FromSqlInterpolated($"SELECT * FROM units WHERE id = {request.UnitId} FOR UPDATE").SingleAsync(ct);
        var hash = Hash(new { customerId, Request = request });
        if (await Replay(request.OperationId, hash, customerId, unit.Id, db, ct) is { } replay) return replay;
        if (!unit.IsActive) return Conflict("stock_unit_inactive");
        // Lock the customer policy until commit so a concurrent revocation cannot authorize a new debt.
        var customer = await db.Customers.FromSqlInterpolated($"SELECT * FROM customers WHERE id = {customerId} FOR UPDATE").SingleAsync(ct);
        if (!customer.IsActive || !customer.AllowContainerReturnLater) return Conflict("container_not_authorized");
        var product = await db.Products.SingleOrDefaultAsync(p => p.Id == request.ProductId, ct);
        if (product is null) return Results.NotFound();
        if (product.Kind == "standard") return Results.Problem(statusCode: 400, title: "Produtos comuns não geram pendências de recipiente.");
        var debt = new ContainerDebt { TenantId = ctx.TenantId!.Value, Id = request.OperationId, CustomerId = customerId, UnitId = unit.Id,
            ProductId = request.ProductId, Quantity = request.Quantity, Reference = request.Reference, PolicyVersion = customer.ContainerPolicyVersion };
        var entry = new ContainerLedgerEntry { TenantId = debt.TenantId, Id = request.OperationId, DebtId = debt.Id, Kind = "pending", Quantity = request.Quantity,
            PendingAfter = request.Quantity, Reason = request.Reason, RequestHash = hash, ActorMembershipId = ctx.MembershipId!.Value, ActorName = await Actor(db, ctx, ct), OccurredAt = debt.CreatedAt };
        db.ContainerDebts.Add(debt); db.ContainerLedgerEntries.Add(entry);
        Audit(db, ctx, debt.Id, "container.pending.created");
        if (!await Save(db, ct)) return Conflict("container_operation_conflict");
        return Results.Created($"/api/v1/tenants/{debt.TenantId}/customers/{customerId}/containers?unitId={unit.Id}", await Response(entry, debt, db, ct));
    }
    private static async Task<IResult> Return(Guid customerId, Guid debtId, ReturnContainersRequest request, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        request = request with { Reason = RegistrationText.Upper(request.Reason) };
        if (!Valid(request, request.OperationId)) return Results.Problem(statusCode: 400, title: "Informe quantidade inteira positiva e um motivo com pelo menos três caracteres.");
        var located = await db.ContainerDebts.AsNoTracking().SingleOrDefaultAsync(d => d.Id == debtId && d.CustomerId == customerId, ct);
        if (located is null || !ctx.CanAccessUnit(located.UnitId)) return Results.NotFound();
        var unit = await db.Units.FromSqlInterpolated($"SELECT * FROM units WHERE id = {located.UnitId} FOR UPDATE").SingleAsync(ct);
        var hash = Hash(new { customerId, debtId, Request = request });
        if (await Replay(request.OperationId, hash, customerId, unit.Id, db, ct) is { } replay) return replay;
        if (!unit.IsActive) return Conflict("stock_unit_inactive");
        var debt = await db.ContainerDebts.SingleAsync(d => d.Id == debtId, ct);
        if (debt.Version != request.ExpectedVersion) return Conflict("container_version_conflict");
        if (request.Quantity > debt.Quantity - debt.ReturnedQuantity) return Conflict("container_return_exceeds_pending");
        var balance = await db.UnitStockBalances.SingleOrDefaultAsync(b => b.UnitId == unit.Id && b.ProductId == debt.ProductId, ct);
        if ((long)(balance?.EmptyQuantity ?? 0) + request.Quantity > int.MaxValue) return Results.Problem(statusCode: 400, title: "A quantidade excede o limite do estoque de vazios.");
        if (balance is null) { balance = new UnitStockBalance { TenantId = debt.TenantId, UnitId = unit.Id, ProductId = debt.ProductId }; db.UnitStockBalances.Add(balance); }
        balance.EmptyQuantity += request.Quantity; balance.Version++;
        debt.ReturnedQuantity += request.Quantity; debt.Version++;
        var stock = new UnitStockMovement { TenantId = debt.TenantId, Id = request.OperationId, UnitId = unit.Id, ProductId = debt.ProductId, Kind = "entry", FullDelta = 0,
            EmptyDelta = request.Quantity, FullAfter = balance.FullQuantity, EmptyAfter = balance.EmptyQuantity, Reason = $"DEVOLUÇÃO DE RECIPIENTES · PENDÊNCIA {debt.Id}",
            RequestHash = hash, ActorMembershipId = ctx.MembershipId!.Value };
        var entry = new ContainerLedgerEntry { TenantId = debt.TenantId, Id = request.OperationId, DebtId = debt.Id, Kind = "return", Quantity = request.Quantity,
            PendingAfter = debt.Quantity - debt.ReturnedQuantity, Reason = request.Reason, RequestHash = hash, ActorMembershipId = ctx.MembershipId!.Value,
            ActorName = await Actor(db, ctx, ct), StockMovementId = stock.Id, OccurredAt = stock.OccurredAt };
        db.UnitStockMovements.Add(stock); db.ContainerLedgerEntries.Add(entry);
        Audit(db, ctx, entry.Id, "container.return.received"); Audit(db, ctx, stock.Id, "stock.entry");
        if (!await Save(db, ct)) return Conflict("container_operation_conflict");
        return Results.Created($"/api/v1/tenants/{debt.TenantId}/customers/{customerId}/containers/history?unitId={unit.Id}", await Response(entry, debt, db, ct));
    }
}
