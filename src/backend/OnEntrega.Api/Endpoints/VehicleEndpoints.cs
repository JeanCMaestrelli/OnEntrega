using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnEntrega.Api.Tenancy;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Domain.Access;
using OnEntrega.Domain.Fleet;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Endpoints;

public static class VehicleEndpoints
{
    public static void MapVehicleEndpoints(this RouteGroupBuilder tenant)
    {
        tenant.MapGet("/vehicles", List).AddEndpointFilter(new PermissionFilter(Permissions.VehiclesRead));
        tenant.MapGet("/vehicles/{vehicleId:guid}", Get).AddEndpointFilter(new PermissionFilter(Permissions.VehiclesRead));
        tenant.MapPost("/vehicles", Create).AddEndpointFilter(new PermissionFilter(Permissions.VehiclesManage));
        tenant.MapPut("/vehicles/{vehicleId:guid}", Update).AddEndpointFilter(new PermissionFilter(Permissions.VehiclesManage));
    }

    private static IQueryable<Vehicle> Accessible(AppDbContext db, TenantContext ctx)
    {
        var ids = ctx.UnitIds.ToArray();
        return db.Vehicles.Where(v => ctx.AllUnits || ids.Contains(v.UnitId));
    }

    private static async Task<IResult> List(Guid? unitId, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        if (unitId.HasValue && !ctx.CanAccessUnit(unitId.Value)) return Results.NotFound();
        var query = Accessible(db, ctx).AsNoTracking();
        if (unitId.HasValue) query = query.Where(v => v.UnitId == unitId);
        var rows = await (from vehicle in query join unit in db.Units on vehicle.UnitId equals unit.Id
                          orderby vehicle.Name, vehicle.Plate select new { Vehicle = vehicle, UnitName = unit.Name }).ToArrayAsync(ct);
        return Results.Ok(rows.Select(row => Response(row.Vehicle, row.UnitName)));
    }

    private static async Task<IResult> Get(Guid vehicleId, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        var vehicle = await Accessible(db, ctx).AsNoTracking().SingleOrDefaultAsync(v => v.Id == vehicleId, ct);
        return vehicle is null ? Results.NotFound() : Results.Ok(Response(vehicle, await UnitName(db, vehicle.UnitId, ct)));
    }

    private static async Task<IResult> Create(CreateVehicleRequest request, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        request = request with { Name = RegistrationText.Upper(request.Name), Plate = NormalizePlate(request.Plate) };
        if (Validate(request, request.Plate) is { } error) return error;
        if (!ctx.CanAccessUnit(request.UnitId)) return Results.NotFound();
        if (!await ActiveUnit(db, request.UnitId, ct)) return InvalidUnit();
        if (await db.Vehicles.AnyAsync(v => v.Plate == request.Plate, ct)) return DuplicatePlate();
        var vehicle = new Vehicle { TenantId = ctx.TenantId!.Value, UnitId = request.UnitId, Name = request.Name, Plate = request.Plate, Type = request.Type };
        db.Vehicles.Add(vehicle);
        Audit(db, ctx, vehicle, "vehicle.created");
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (Unique(ex)) { return DuplicatePlate(); }
        return Results.Created($"/api/v1/tenants/{vehicle.TenantId}/vehicles/{vehicle.Id}", Response(vehicle, await UnitName(db, vehicle.UnitId, ct)));
    }

    private static async Task<IResult> Update(Guid vehicleId, UpdateVehicleRequest request, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        request = request with { Name = RegistrationText.Upper(request.Name), Plate = NormalizePlate(request.Plate) };
        if (Validate(request, request.Plate) is { } error) return error;
        var vehicle = await db.Vehicles.FromSqlInterpolated($"SELECT * FROM vehicles WHERE id = {vehicleId} FOR UPDATE")
            .SingleOrDefaultAsync(v => ctx.AllUnits || ctx.UnitIds.ToArray().Contains(v.UnitId), ct);
        if (vehicle is null || !ctx.CanAccessUnit(request.UnitId)) return Results.NotFound();
        if (vehicle.Version != request.ExpectedVersion) return Conflict();
        if ((!request.IsActive || request.UnitId != vehicle.UnitId)
            && await db.OperationalShifts.AnyAsync(s => s.VehicleId == vehicleId && s.Status != "closed", ct))
            return Results.Conflict(new { code = "vehicle_active_shift" });
        if (!await ActiveUnit(db, request.UnitId, ct)) return InvalidUnit();
        if (await db.Vehicles.AnyAsync(v => v.Id != vehicleId && v.Plate == request.Plate, ct)) return DuplicatePlate();
        vehicle.Name = request.Name; vehicle.Plate = request.Plate; vehicle.Type = request.Type;
        vehicle.UnitId = request.UnitId; vehicle.IsActive = request.IsActive; vehicle.Version++;
        Audit(db, ctx, vehicle, "vehicle.updated");
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(); }
        catch (DbUpdateException ex) when (Unique(ex)) { return DuplicatePlate(); }
        return Results.Ok(Response(vehicle, await UnitName(db, vehicle.UnitId, ct)));
    }

    private static string NormalizePlate(string? value) => Regex.Replace((value ?? "").Trim().ToUpperInvariant(), @"[\s-]", "");
    private static string DisplayPlate(string plate) => char.IsDigit(plate[4]) ? plate.Insert(3, "-") : plate;
    private static VehicleResponse Response(Vehicle v, string unitName) => new(v.Id, v.Name, DisplayPlate(v.Plate), v.Type, v.UnitId, unitName, v.IsActive, v.Version);
    private static Task<bool> ActiveUnit(AppDbContext db, Guid id, CancellationToken ct) => db.Units.AnyAsync(u => u.Id == id && u.IsActive, ct);
    private static Task<string> UnitName(AppDbContext db, Guid id, CancellationToken ct) => db.Units.Where(u => u.Id == id).Select(u => u.Name).SingleAsync(ct);
    private static IResult InvalidUnit() => Results.Problem(statusCode: 400, title: "Selecione uma filial ativa desta empresa.");
    private static IResult DuplicatePlate() => Results.Conflict(new { code = "vehicle_plate_exists" });
    private static IResult Conflict() => Results.Conflict(new { code = "vehicle_version_conflict" });
    private static bool Unique(DbUpdateException ex) => ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
    private static void Audit(AppDbContext db, TenantContext ctx, Vehicle vehicle, string action) => db.AuditEvents.Add(new AuditEvent { TenantId = vehicle.TenantId, ActorUserId = ctx.UserId!.Value, EntityId = vehicle.Id, Action = action });
    private static IResult? Validate(object request, string plate)
    {
        var errors = new List<ValidationResult>();
        Validator.TryValidateObject(request, new ValidationContext(request), errors, true);
        if (!Regex.IsMatch(plate, "^[A-Z]{3}[0-9][A-Z0-9][0-9]{2}$")) errors.Add(new ValidationResult("Informe uma placa no formato ABC-1234 ou ABC1D23.", ["Plate"]));
        return errors.Count == 0 ? null : Results.ValidationProblem(errors.SelectMany(e => e.MemberNames.Select(name => (name, e.ErrorMessage)))
            .GroupBy(e => e.name).ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage ?? "Valor inválido.").ToArray()));
    }
}
