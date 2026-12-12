using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnEntrega.Api.Tenancy;
using OnEntrega.Api.Authentication;
using OnEntrega.Application.Access;
using OnEntrega.Application.Maps;
using OnEntrega.Contracts.V1;
using OnEntrega.Domain.Access;
using OnEntrega.Infrastructure.Authentication;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Endpoints;

public static class AccessEndpoints
{
    public static void MapAccessEndpoints(this WebApplication app)
    {
        app.MapPut("/api/v1/platform/users/{userId:guid}", UpdateCompanyUser).RequireAuthorization("PlatformAdmin");
        app.MapPost("/api/v1/auth/company-login", CompanyLogin).RequireRateLimiting("auth");
        app.MapPost("/api/v1/platform/users", CreateUser).RequireAuthorization("PlatformAdmin");
        app.MapPut("/api/v1/platform/team/{userId:guid}", UpdatePlatformMember).RequireAuthorization("PlatformAdmin");
        app.MapPost("/api/v1/platform/team", CreatePlatformMember).RequireAuthorization("PlatformAdmin");
        app.MapGet("/api/v1/platform/tenants/{tenantId:guid}", GetPlatformTenant).RequireAuthorization("PlatformAdmin");
        app.MapPut("/api/v1/platform/tenants/{tenantId:guid}", UpdatePlatformTenant).RequireAuthorization("PlatformAdmin");
        app.MapPost("/api/v1/platform/tenants", CreateTenant).RequireAuthorization("PlatformAdmin");
        var tenant = app.MapGroup("/api/v1/tenants/{tenantId:guid}")
            .RequireAuthorization().AddEndpointFilter<TenantScopeFilter>();
        tenant.MapVehicleEndpoints();
        tenant.MapCustomerEndpoints();
        tenant.MapCatalogEndpoints();
        tenant.MapInventoryEndpoints();
        tenant.MapContainerEndpoints();
        tenant.MapPaymentEndpoints();
        tenant.MapOrderEndpoints();
        tenant.MapShiftEndpoints();
        tenant.MapOverviewEndpoints();
        tenant.MapFinanceEndpoints();
        tenant.MapOperationMapEndpoints();
        tenant.MapGet("/context", (TenantContext ctx) => Results.Ok(new ContextResponse(
            ctx.TenantId!.Value, ctx.MembershipId!.Value, ctx.AllUnits,
            ctx.UnitIds.ToArray(), ctx.Permissions.Order().ToArray())));
        tenant.MapGet("/units/address-location/config", (IAddressGeocoder geocoder) => Results.Ok(new { geocodingAvailable = geocoder.Available }))
            .AddEndpointFilter(new PermissionFilter(Permissions.UnitsManage));
        tenant.MapPost("/units/address-location/search", SearchUnitLocation).AddEndpointFilter(new PermissionFilter(Permissions.UnitsManage)).RequireRateLimiting("geocoding");
        tenant.MapGet("/units", GetUnits).AddEndpointFilter(new PermissionFilter(Permissions.UnitsRead));
        tenant.MapGet("/units/{unitId:guid}", GetUnit).AddEndpointFilter(new PermissionFilter(Permissions.UnitsRead));
        tenant.MapPost("/units", CreateUnit).AddEndpointFilter(new PermissionFilter(Permissions.UnitsManage));
        tenant.MapPut("/units/{unitId:guid}", UpdateUnit).AddEndpointFilter(new PermissionFilter(Permissions.UnitsManage));
        tenant.MapGet("/roles", GetRoles).AddEndpointFilter(new PermissionFilter(Permissions.MembersManage));
        tenant.MapGet("/members", GetMembers).AddEndpointFilter(new PermissionFilter(Permissions.MembersRead));
        tenant.MapPost("/members", AddMember).AddEndpointFilter(new PermissionFilter(Permissions.MembersManage));
        tenant.MapPost("/members/register", CreateMember).AddEndpointFilter(new PermissionFilter(Permissions.MembersManage));
        tenant.MapPost("/members/by-phone", AddMemberByPhone).AddEndpointFilter(new PermissionFilter(Permissions.MembersManage));
        tenant.MapPost("/members/by-email", AddMemberByEmail).AddEndpointFilter(new PermissionFilter(Permissions.MembersManage));
        tenant.MapPut("/members/{membershipId:guid}", UpdateMember).AddEndpointFilter(new PermissionFilter(Permissions.MembersManage));
        tenant.MapDelete("/members/{membershipId:guid}", RevokeMember)
            .AddEndpointFilter(new PermissionFilter(Permissions.MembersManage));
    }

    private static async Task<IResult> UpdatePlatformMember(Guid userId, UpdatePlatformMemberRequest request,
        HttpContext http, UserManager<AppUser> users)
    {
        if (Validate(request) is { } error) return error;
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is not { IsPlatformAdmin: true }) return Results.NotFound();
        if (!request.IsActive && http.User.FindFirstValue(ClaimTypes.NameIdentifier) == userId.ToString())
            return Results.Problem(statusCode: 400, title: "Você não pode desativar seu próprio acesso.");
        user.Email = request.Email.Trim();
        user.UserName = user.Email;
        user.IsActive = request.IsActive;
        var result = await users.UpdateAsync(user);
        if (!result.Succeeded)
            return Results.ValidationProblem(result.Errors.GroupBy(e => e.Code)
                .ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray()));
        return Results.Ok(new PlatformMemberResponse(user.Id, user.Email!, user.IsActive));
    }

    private static async Task<IResult> CreateUser(CreateCompanyUserRequest request, UserManager<AppUser> users)
    {
        request = request with { Name = RegistrationText.Upper(request.Name) };
        if (Validate(request) is { } error) return error;
        var phone = CompanyPhone.Normalize(request.PhoneNumber);
        if (phone is null) return Results.Problem(statusCode: 400, title: "Informe um celular com DDD e 9 dígitos.");
        var user = new AppUser { Id = Guid.NewGuid(), Name = request.Name, PhoneNumber = phone, UserName = phone };
        var result = await users.CreateAsync(user, request.Password);
        if (!result.Succeeded) return IdentityErrors(result);
        return Results.Ok(new UserResponse(user.Id, null, user.Name, user.PhoneNumber));
    }

    private static async Task<IResult> UpdateCompanyUser(Guid userId, UpdateCompanyUserRequest request, UserManager<AppUser> users)
    {
        request = request with { Name = RegistrationText.Upper(request.Name) };
        if (Validate(request) is { } error) return error;
        var phone = CompanyPhone.Normalize(request.PhoneNumber);
        if (phone is null) return Results.Problem(statusCode: 400, title: "Informe um celular com DDD e 9 dígitos.");
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null || user.IsPlatformAdmin) return Results.NotFound();
        user.Name = request.Name; user.PhoneNumber = phone; user.UserName = phone; user.Email = null;
        var result = await users.UpdateAsync(user);
        if (!result.Succeeded) return IdentityErrors(result);
        return Results.Ok(new UserResponse(user.Id, null, user.Name, user.PhoneNumber));
    }

    private static IResult IdentityErrors(IdentityResult result) => Results.ValidationProblem(result.Errors.GroupBy(e => e.Code)
        .ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray()));

    private static async Task<IResult> CompanyLogin(CompanyLoginRequest request, bool? useCookies,
        UserManager<AppUser> users, SignInManager<AppUser> signIn)
    {
        if (Validate(request) is not null) return Results.Unauthorized();
        var phone = CompanyPhone.Normalize(request.PhoneNumber);
        var user = phone is null ? null : await users.FindByNameAsync(phone);
        if (user is not { IsActive: true, IsPlatformAdmin: false } || user.PhoneNumber != phone) return Results.Unauthorized();
        signIn.AuthenticationScheme = useCookies == false ? IdentityConstants.BearerScheme : IdentityConstants.ApplicationScheme;
        var result = await signIn.PasswordSignInAsync(user, request.Password, isPersistent: true, lockoutOnFailure: false);
        return result.Succeeded ? Results.Empty : Results.Unauthorized();
    }

    private static async Task<IResult> CreatePlatformMember(CreateUserRequest request, UserManager<AppUser> users)
    {
        if (Validate(request) is { } error) return error;
        var user = new AppUser { Id = Guid.NewGuid(), Email = request.Email.Trim(), UserName = request.Email.Trim(), IsPlatformAdmin = true };
        var result = await users.CreateAsync(user, request.Password);
        if (!result.Succeeded)
            return Results.ValidationProblem(result.Errors.GroupBy(e => e.Code)
                .ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray()));
        return Results.Ok(new PlatformMemberResponse(user.Id, user.Email!, user.IsActive));
    }

    private static async Task<IResult> GetPlatformTenant(Guid tenantId, HttpContext http, AppDbContext db, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        var actor = Guid.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        await using var tx = await TenantTransaction.BeginAsync(db, actor, ct);
        var company = await db.Tenants.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(t => t.Id == tenantId, ct);
        await tx.CommitAsync(ct);
        return company is null ? Results.NotFound() : Results.Ok(ToPlatformResponse(company));
    }

    private static async Task<IResult> UpdatePlatformTenant(Guid tenantId, UpdateTenantRequest request,
        HttpContext http, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        request = request with { Name = RegistrationText.Upper(request.Name), LegalName = RegistrationText.Upper(request.LegalName) };
        if (Validate(request) is { } error) return error;
        var actor = Guid.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        await using var tx = await TenantTransaction.BeginAsync(db, actor, ct);
        await TenantTransaction.SelectTenantAsync(db, ctx, tenantId, actor, ct);
        var company = await db.Tenants.SingleOrDefaultAsync(t => t.Id == tenantId, ct);
        if (company is null) return Results.NotFound();
        if (company.Version != request.ExpectedVersion) return TenantVersionConflict();
        company.Name = request.Name; company.LegalName = request.LegalName; company.IsActive = request.IsActive; company.Version++;
        Audit(db, company.Id, actor, "tenant.updated", company.Id);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return TenantVersionConflict(); }
        await tx.CommitAsync(ct);
        return Results.Ok(ToPlatformResponse(company));
    }

    private static PlatformTenantResponse ToPlatformResponse(Tenant company) => new(company.Id, company.Name, company.LegalName, company.IsActive, company.Version);
    private static IResult TenantVersionConflict() => Results.Conflict(new { code = "tenant_version_conflict", message = "A empresa foi alterada. Atualize os dados e tente novamente." });

    private static async Task<IResult> CreateTenant(CreateTenantRequest request, HttpContext http,
        AppDbContext db, TenantContext ctx, UserManager<AppUser> users, CancellationToken ct)
    {
        request = request with { Name = RegistrationText.Upper(request.Name), LegalName = RegistrationText.Upper(request.LegalName),
            UnitName = RegistrationText.Upper(request.UnitName), UnitAddress = RegistrationText.Upper(request.UnitAddress),
            UnitAddressDetails = RegistrationText.Upper(request.UnitAddressDetails) };
        if (Validate(request) is { } error) return error;
        if (request.OwnerUserId == Guid.Empty || await users.FindByIdAsync(request.OwnerUserId.ToString()) is not { IsActive: true, IsPlatformAdmin: false })
            return Results.Problem(statusCode: 400, title: "Informe uma identidade ativa para o responsável.");
        var actor = Guid.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var company = new Tenant { Name = request.Name.Trim(), LegalName = request.LegalName };
        await using var tx = await TenantTransaction.BeginAsync(db, actor, ct);
        await TenantTransaction.SelectTenantAsync(db, ctx, company.Id, actor, ct);
        var unit = new Unit { TenantId = company.Id, Name = request.UnitName.Trim(), Address = request.UnitAddress.Trim() };
        ApplyAddress(unit, request.UnitAddress, request.UnitAddressDetails);
        var membership = new TenantMembership { TenantId = company.Id, UserId = request.OwnerUserId, AllUnits = true };
        var adminRole = new TenantRole { TenantId = company.Id, Name = "Administrador" };
        var attendantRole = new TenantRole { TenantId = company.Id, Name = "Atendente" };
        var driverRole = new TenantRole { TenantId = company.Id, Name = "Entregador" };
        db.AddRange(company, unit, membership, adminRole, attendantRole, driverRole);
        db.RolePermissions.AddRange(Permissions.All.Select(p => new RolePermission
            { TenantId = company.Id, RoleId = adminRole.Id, Permission = p }));
        db.RolePermissions.AddRange(new[] { attendantRole, driverRole }.Select(r => new RolePermission
            { TenantId = company.Id, RoleId = r.Id, Permission = Permissions.UnitsRead }));
        db.RolePermissions.Add(new RolePermission { TenantId = company.Id, RoleId = attendantRole.Id, Permission = Permissions.VehiclesRead });
        db.RolePermissions.Add(new RolePermission { TenantId = company.Id, RoleId = attendantRole.Id, Permission = Permissions.ShiftsRead });
        db.RolePermissions.Add(new RolePermission { TenantId = company.Id, RoleId = driverRole.Id, Permission = Permissions.ShiftsOperate });
        db.RolePermissions.Add(new RolePermission { TenantId = company.Id, RoleId = attendantRole.Id, Permission = Permissions.CatalogRead });
        db.RolePermissions.Add(new RolePermission { TenantId = company.Id, RoleId = attendantRole.Id, Permission = Permissions.InventoryRead });
        db.RolePermissions.Add(new RolePermission { TenantId = company.Id, RoleId = attendantRole.Id, Permission = Permissions.CustomerContainersRead });
        db.RolePermissions.AddRange(new[] { Permissions.CustomerPaymentsRead, Permissions.CustomerPaymentsManage }.Select(p => new RolePermission { TenantId = company.Id, RoleId = attendantRole.Id, Permission = p }));
        db.RolePermissions.AddRange(new[] { Permissions.OrdersRead, Permissions.OrdersManage }.Select(p => new RolePermission { TenantId = company.Id, RoleId = attendantRole.Id, Permission = p }));
        db.RolePermissions.AddRange(new[] { Permissions.CustomersRead, Permissions.CustomersManage }.Select(p =>
            new RolePermission { TenantId = company.Id, RoleId = attendantRole.Id, Permission = p }));
        db.MembershipRoles.Add(new MembershipRole { TenantId = company.Id, MembershipId = membership.Id, RoleId = adminRole.Id });
        Audit(db, company.Id, actor, "tenant.created", company.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/api/v1/tenants/{company.Id}/context", new TenantResponse(company.Id, company.Name, unit.Id, company.LegalName));
    }

    private static async Task<IResult> SearchUnitLocation(AddressDetails request, IAddressGeocoder geocoder, CancellationToken ct)
    {
        var address = RegistrationText.Upper(request)!;
        if (!Validator.TryValidateObject(address, new ValidationContext(address), [], true))
            return Results.Problem(statusCode: 400, title: "Preencha o endereço completo antes de buscar a localização.");
        if (!geocoder.Available) return Results.Problem(statusCode: 503, title: "Busca de endereços ainda não configurada. Marque o ponto manualmente ou salve com localização pendente.");
        try
        {
            var results = await geocoder.SearchAsync(new(address.PostalCode, address.Street, address.Number, address.City, address.State), ct);
            return Results.Ok(GeocodingMatches.ForPostalCode(results, address.PostalCode)
                .Select(x => new GeocodingCandidate(x.Latitude, x.Longitude, x.Address, x.Precision, x.PostalCode!)));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        { return Results.Problem(statusCode: 503, title: "A busca está indisponível. Marque o ponto manualmente ou salve com localização pendente."); }
    }

    private static async Task<IResult> GetUnits(AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        var allowed = ctx.UnitIds.ToArray();
        var units = await db.Units.AsNoTracking().Where(u => ctx.AllUnits || allowed.Contains(u.Id))
            .OrderBy(u => u.Name).ToArrayAsync(ct);
        return Results.Ok(units.Select(ToResponse));
    }

    private static async Task<IResult> GetUnit(Guid unitId, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        if (!ctx.CanAccessUnit(unitId)) return Results.NotFound();
        var unit = await db.Units.AsNoTracking().SingleOrDefaultAsync(u => u.Id == unitId, ct);
        return unit is null ? Results.NotFound() : Results.Ok(ToResponse(unit));
    }

    private static async Task<IResult> CreateUnit(CreateUnitRequest request, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        request = request with { Name = RegistrationText.Upper(request.Name), Address = RegistrationText.Upper(request.Address),
            AddressDetails = RegistrationText.Upper(request.AddressDetails), Location = request.Location is { } point ? point with { ConfirmedAddress = RegistrationText.Upper(point.ConfirmedAddress) } : null };
        if (Validate(request) is { } error) return error;
        // Only a company-wide administrator can create additional units.
        if (!ctx.AllUnits) return Results.Forbid();
        var unit = new Unit { TenantId = ctx.TenantId!.Value, Name = request.Name.Trim(), Address = request.Address.Trim() };
        ApplyAddress(unit, request.Address, request.AddressDetails, request.Location);
        db.Units.Add(unit);
        Audit(db, unit.TenantId, ctx.UserId!.Value, "unit.created", unit.Id);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/tenants/{unit.TenantId}/units/{unit.Id}", ToResponse(unit));
    }

    private static async Task<IResult> UpdateUnit(Guid unitId, UpdateUnitRequest request,
        AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        request = request with { Name = RegistrationText.Upper(request.Name), Address = RegistrationText.Upper(request.Address),
            AddressDetails = RegistrationText.Upper(request.AddressDetails), Location = request.Location is { } point ? point with { ConfirmedAddress = RegistrationText.Upper(point.ConfirmedAddress) } : null };
        if (Validate(request) is { } error) return error;
        if (!ctx.CanAccessUnit(unitId)) return Results.NotFound();
        var unit = await db.Units.SingleOrDefaultAsync(u => u.Id == unitId, ct);
        if (unit is null) return Results.NotFound();
        if (unit.Version != request.ExpectedVersion) return VersionConflict();
        unit.Name = request.Name.Trim(); ApplyAddress(unit, request.Address, request.AddressDetails, request.Location); unit.Version++;
        Audit(db, unit.TenantId, ctx.UserId!.Value, "unit.updated", unit.Id);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return VersionConflict(); }
        return Results.Ok(ToResponse(unit));
    }

    private static async Task<IResult> GetRoles(AppDbContext db, CancellationToken ct)
    {
        var roles = await db.TenantRoles.AsNoTracking().OrderBy(r => r.Name).ToArrayAsync(ct);
        var permissions = await db.RolePermissions.AsNoTracking().ToArrayAsync(ct);
        return Results.Ok(roles.Select(r => new RoleResponse(r.Id, r.Name,
            permissions.Where(p => p.RoleId == r.Id).Select(p => p.Permission).Order().ToArray())));
    }

    private static async Task<IResult> GetMembers(AppDbContext db, CancellationToken ct)
    {
        var members = await (from member in db.Memberships.AsNoTracking()
                             join user in db.Users.AsNoTracking() on member.UserId equals user.Id
                             orderby member.DisplayName ?? user.Name, user.PhoneNumber
                             select new { member.Id, member.UserId, member.IsActive, member.AllUnits, user.Email, Name = member.DisplayName ?? user.Name, user.PhoneNumber, member.Version }).ToArrayAsync(ct);
        var roles = await (from link in db.MembershipRoles.AsNoTracking()
                           join role in db.TenantRoles.AsNoTracking() on link.RoleId equals role.Id
                           select new { link.MembershipId, role.Name }).ToArrayAsync(ct);
        var units = await db.MembershipUnits.AsNoTracking().ToArrayAsync(ct);
        return Results.Ok(members.Select(m => new MemberResponse(m.Id, m.UserId, m.IsActive, m.AllUnits,
            m.Email, roles.Where(r => r.MembershipId == m.Id).Select(r => r.Name).ToArray(),
            units.Where(u => u.MembershipId == m.Id).Select(u => u.UnitId).ToArray(), m.Name, m.PhoneNumber, m.Version)));
    }

    private static async Task<IResult> CreateMember(CreateMemberRequest request, AppDbContext db,
        TenantContext ctx, UserManager<AppUser> users, CancellationToken ct)
    {
        if (!ctx.AllUnits) return Results.Forbid();
        request = request with { Name = RegistrationText.Upper(request.Name) };
        if (Validate(request) is { } error) return error;
        var phone = CompanyPhone.Normalize(request.PhoneNumber);
        if (phone is null) return Results.Problem(statusCode: 400, title: "Informe um celular com DDD e 9 dígitos.");
        var ids = request.AllUnits ? [] : request.UnitIds?.Distinct().ToArray() ?? [];
        if (!await db.TenantRoles.AnyAsync(r => r.Id == request.RoleId, ct))
            return Results.Problem(statusCode: 400, title: "Perfil não pertence à empresa.");
        if ((!request.AllUnits && ids.Length == 0) || await db.Units.CountAsync(u => ids.Contains(u.Id) && u.IsActive, ct) != ids.Length)
            return Results.Problem(statusCode: 400, title: "Informe unidades ativas da empresa.");
        if (await db.Users.AnyAsync(u => u.UserName == phone || u.PhoneNumber == phone, ct)) return MemberPhoneExists();
        var user = new AppUser { Id = Guid.NewGuid(), Name = request.Name, PhoneNumber = phone, UserName = phone };
        IdentityResult created;
        try { created = await users.CreateAsync(user, request.Password); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return MemberPhoneExists(); }
        if (!created.Succeeded)
            return created.Errors.Any(e => e.Code == "DuplicateUserName") ? MemberPhoneExists() : IdentityErrors(created);
        // Identity and membership use this request's DbContext and TenantScopeFilter transaction.
        // A failure in the membership rolls back the new login as well.
        return await AddMember(new AddMemberRequest(user.Id, request.RoleId, request.AllUnits, ids, request.Name), db, ctx, users, ct);
    }

    private static IResult MemberPhoneExists() => Results.Conflict(new { code = "member_phone_exists" });

    private static async Task<IResult> AddMemberByPhone(AddMemberByPhoneRequest request, AppDbContext db,
        TenantContext ctx, UserManager<AppUser> users, CancellationToken ct)
    {
        request = request with { Name = request.Name is null ? null : RegistrationText.Upper(request.Name) };
        if (Validate(request) is { } error) return error;
        var phone = CompanyPhone.Normalize(request.PhoneNumber);
        var user = phone is null ? null : await users.FindByNameAsync(phone);
        if (user is not { IsActive: true, IsPlatformAdmin: false } || user.PhoneNumber != phone)
            return Results.Problem(statusCode: 400, title: "Não foi possível vincular este acesso. Confirme o celular com o administrador da plataforma.");
        return await AddMember(new AddMemberRequest(user.Id, request.RoleId, request.AllUnits, request.UnitIds, request.Name), db, ctx, users, ct);
    }

    private static async Task<IResult> AddMemberByEmail(AddMemberByEmailRequest request, AppDbContext db,
        TenantContext ctx, UserManager<AppUser> users, CancellationToken ct)
    {
        if (Validate(request) is { } error) return error;
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is not { IsActive: true, IsPlatformAdmin: false })
            return Results.Problem(statusCode: 400, title: "Não foi possível vincular este acesso. Confirme o e-mail com o administrador da plataforma.");
        return await AddMember(new AddMemberRequest(user.Id, request.RoleId, request.AllUnits, request.UnitIds), db, ctx, users, ct);
    }

    private static async Task<IResult> AddMember(AddMemberRequest request, AppDbContext db,
        TenantContext ctx, UserManager<AppUser> users, CancellationToken ct)
    {
        request = request with { Name = request.Name is null ? null : RegistrationText.Upper(request.Name) };
        if (Validate(request) is { } validation) return validation;
        if (!ctx.AllUnits) return Results.Forbid();
        var ids = request.UnitIds?.Distinct().ToArray() ?? [];
        if (request.UserId == Guid.Empty || await users.FindByIdAsync(request.UserId.ToString()) is not { IsActive: true, IsPlatformAdmin: false })
            return Results.Problem(statusCode: 400, title: "Identidade inválida ou inativa.");
        if (!await db.TenantRoles.AnyAsync(r => r.Id == request.RoleId, ct))
            return Results.Problem(statusCode: 400, title: "Perfil não pertence à empresa.");
        if ((!request.AllUnits && ids.Length == 0)
            || await db.Units.CountAsync(u => ids.Contains(u.Id) && u.IsActive, ct) != ids.Length)
            return Results.Problem(statusCode: 400, title: "Informe unidades ativas da empresa.");
        if (await db.Memberships.AnyAsync(m => m.UserId == request.UserId, ct))
            return Results.Conflict(new { code = "membership_exists" });
        var member = new TenantMembership { TenantId = ctx.TenantId!.Value, UserId = request.UserId, AllUnits = request.AllUnits, DisplayName = request.Name };
        db.Memberships.Add(member);
        db.MembershipRoles.Add(new MembershipRole { TenantId = member.TenantId, MembershipId = member.Id, RoleId = request.RoleId });
        db.MembershipUnits.AddRange(ids.Select(id => new MembershipUnit { TenantId = member.TenantId, MembershipId = member.Id, UnitId = id }));
        Audit(db, member.TenantId, ctx.UserId!.Value, "membership.created", member.Id);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return Results.Conflict(new { code = "membership_exists" }); }
        return Results.Created($"/api/v1/tenants/{member.TenantId}/members/{member.Id}",
            new MemberResponse(member.Id, member.UserId, member.IsActive, member.AllUnits));
    }

    private static async Task<IResult> UpdateMember(Guid membershipId, UpdateMemberRequest request,
        AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        if (!ctx.AllUnits) return Results.Forbid();
        request = request with { Name = RegistrationText.Upper(request.Name) };
        if (Validate(request) is { } error) return error;
        var member = await db.Memberships.FromSqlInterpolated($"SELECT * FROM tenant_memberships WHERE id = {membershipId} FOR UPDATE")
            .SingleOrDefaultAsync(m => m.IsActive, ct);
        if (member is null) return Results.NotFound();
        if (member.Version != request.ExpectedVersion) return MemberVersionConflict();
        var ids = request.AllUnits ? [] : request.UnitIds?.Distinct().ToArray() ?? [];
        if (!await db.TenantRoles.AnyAsync(r => r.Id == request.RoleId, ct))
            return Results.Problem(statusCode: 400, title: "Perfil não pertence à empresa.");
        if ((!request.AllUnits && ids.Length == 0) || await db.Units.CountAsync(u => ids.Contains(u.Id) && u.IsActive, ct) != ids.Length)
            return Results.Problem(statusCode: 400, title: "Informe unidades ativas da empresa.");
        var roles = await db.MembershipRoles.Where(r => r.MembershipId == member.Id).ToArrayAsync(ct);
        var units = await db.MembershipUnits.Where(u => u.MembershipId == member.Id).ToArrayAsync(ct);
        if (member.Id == ctx.MembershipId)
        {
            if (member.AllUnits != request.AllUnits || !roles.Any(r => r.RoleId == request.RoleId)
                || (!member.AllUnits && !units.Select(u => u.UnitId).ToHashSet().SetEquals(ids)))
                return Results.Problem(statusCode: 400, title: "Não é permitido alterar seu próprio perfil ou suas unidades nesta tela.");
        }
        else
        {
            member.AllUnits = request.AllUnits;
            db.MembershipRoles.RemoveRange(roles.Where(r => r.RoleId != request.RoleId));
            if (!roles.Any(r => r.RoleId == request.RoleId))
                db.MembershipRoles.Add(new MembershipRole { TenantId = member.TenantId, MembershipId = member.Id, RoleId = request.RoleId });
            db.MembershipUnits.RemoveRange(units.Where(u => !ids.Contains(u.UnitId)));
            db.MembershipUnits.AddRange(ids.Where(id => !units.Any(u => u.UnitId == id))
                .Select(id => new MembershipUnit { TenantId = member.TenantId, MembershipId = member.Id, UnitId = id }));
        }
        member.DisplayName = request.Name; member.Version++;
        Audit(db, member.TenantId, ctx.UserId!.Value, "membership.updated", member.Id);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return MemberVersionConflict(); }
        return Results.NoContent();
    }

    private static IResult MemberVersionConflict() => Results.Conflict(new { code = "member_version_conflict", message = "O integrante foi alterado. Atualize os dados e tente novamente." });

    private static async Task<IResult> RevokeMember(Guid membershipId, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        if (!ctx.AllUnits) return Results.Forbid();
        if (membershipId == ctx.MembershipId)
            return Results.Problem(statusCode: 400, title: "Não é permitido revogar seu próprio vínculo nesta operação.");
        var member = await db.Memberships.FromSqlInterpolated($"SELECT * FROM tenant_memberships WHERE id = {membershipId} FOR UPDATE").SingleOrDefaultAsync(ct);
        if (member is null) return Results.NotFound();
        member.IsActive = false; member.Version++;
        Audit(db, member.TenantId, ctx.UserId!.Value, "membership.revoked", member.Id);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return MemberVersionConflict(); }
        return Results.NoContent();
    }

    private static AddressDetails? UnitDetails(Unit u) => u.PostalCode is null ? null : new(u.PostalCode, u.Street!, u.Number!, u.Neighborhood!, u.City!, u.State!);
    private static UnitResponse ToResponse(Unit u) => new(u.Id, u.Name, u.Address, u.IsActive, u.Version, UnitDetails(u),
        u.Latitude.HasValue ? new(u.Latitude.Value, u.Longitude!.Value, u.LocationProvider!, UnitDetails(u)!, u.LocationConfirmedAt!.Value) : null);

    private static void ApplyAddress(Unit unit, string legacyAddress, AddressDetails? details, UnitLocationRequest? location = null)
    {
        var oldDetails = UnitDetails(unit);
        var physicalChange = details is null ? unit.Address != legacyAddress.Trim() : oldDetails != details;
        if (location is not null) {
            unit.Latitude = location.Latitude; unit.Longitude = location.Longitude;
            unit.LocationProvider = location.Provider; unit.LocationConfirmedAt = DateTimeOffset.UtcNow;
        } else if (physicalChange) {
            unit.Latitude = unit.Longitude = null; unit.LocationProvider = null; unit.LocationConfirmedAt = null;
        }
        if (details is null)
        {
            // Legacy clients can still edit free-text addresses without leaving stale structured data.
            if (unit.Address != legacyAddress.Trim())
            {
                unit.PostalCode = unit.Street = unit.Number = unit.Neighborhood = unit.City = unit.State = null;
            }
            unit.Address = legacyAddress.Trim();
            return;
        }
        unit.PostalCode = details.PostalCode;
        unit.Street = details.Street.Trim(); unit.Number = details.Number.Trim();
        unit.Neighborhood = details.Neighborhood.Trim(); unit.City = details.City.Trim(); unit.State = details.State;
        unit.Address = $"{unit.Street}, {unit.Number} — {unit.Neighborhood}, {unit.City}/{unit.State} · CEP {unit.PostalCode[..5]}-{unit.PostalCode[5..]}";
    }
    private static IResult VersionConflict() => Results.Conflict(new { code = "version_conflict", message = "A unidade foi alterada. Atualize os dados e tente novamente." });
    private static void Audit(AppDbContext db, Guid tenant, Guid actor, string action, Guid entity) =>
        db.AuditEvents.Add(new AuditEvent { TenantId = tenant, ActorUserId = actor, Action = action, EntityId = entity });

    private static IResult? Validate(object request)
    {
        var errors = new List<ValidationResult>();
        Validator.TryValidateObject(request, new ValidationContext(request), errors, true);
        var details = request switch
        {
            CreateTenantRequest tenant => tenant.UnitAddressDetails,
            CreateUnitRequest unit => unit.AddressDetails,
            UpdateUnitRequest unit => unit.AddressDetails,
            _ => null
        };
        if (details is not null) Validator.TryValidateObject(details, new ValidationContext(details), errors, true);
        var location = request switch { CreateUnitRequest unit => unit.Location, UpdateUnitRequest unit => unit.Location, _ => null };
        if (location is not null && (!double.IsFinite(location.Latitude) || !double.IsFinite(location.Longitude)
            || Math.Abs(location.Latitude) > 90 || Math.Abs(location.Longitude) > 180 || location.Provider is not ("manual" or "geoapify")
            || details is null || location.ConfirmedAddress is null || location.ConfirmedAddress != details))
            errors.Add(new ValidationResult("Confira novamente a localização desta filial no mapa.", ["Location"]));
        if (errors.Count == 0) return null;
        return Results.ValidationProblem(errors.SelectMany(e => e.MemberNames.Select(name => (name, e.ErrorMessage)))
            .GroupBy(e => e.name).ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage ?? "Valor inválido.").ToArray()));
    }
}
