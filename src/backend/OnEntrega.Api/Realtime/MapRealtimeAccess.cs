using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnEntrega.Application.Access;
using OnEntrega.Domain.Access;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Realtime;

public sealed record MapViewer(Guid UserId, Guid TenantId, Guid UnitId, string SecurityStamp);
public sealed class MapRealtimeRequirement : IAuthorizationRequirement;

// Uses a short, fresh RLS transaction both at connection time and before delivery.
// A hub principal alone does not reflect revoked memberships or changed unit permissions.
public sealed class MapRealtimeAccess(AppDbContext db, TenantContext tenant)
{
    public async Task<bool> AllowedAsync(MapViewer viewer, CancellationToken ct)
    {
        await using var tx = await TenantTransaction.BeginAsync(db, viewer.UserId, ct);
        if (!await db.Users.AsNoTracking().AnyAsync(u => u.Id == viewer.UserId && u.IsActive
                && u.SecurityStamp == viewer.SecurityStamp, ct)) return false;
        var membership = await db.Memberships.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(
            m => m.TenantId == viewer.TenantId && m.UserId == viewer.UserId && m.IsActive, ct);
        if (membership is null) return false;
        await TenantTransaction.SelectTenantAsync(db, tenant, viewer.TenantId, viewer.UserId, ct);
        if (!await db.Tenants.AnyAsync(t => t.IsActive, ct)
            || !await db.Units.AnyAsync(u => u.Id == viewer.UnitId, ct)) return false;
        if (!membership.AllUnits && !await db.MembershipUnits.AnyAsync(
                u => u.MembershipId == membership.Id && u.UnitId == viewer.UnitId, ct)) return false;
        var permissions = await (from role in db.MembershipRoles
                                 join permission in db.RolePermissions on role.RoleId equals permission.RoleId
                                 where role.MembershipId == membership.Id
                                 select permission.Permission).Distinct().ToArrayAsync(ct);
        return permissions.Contains(Permissions.OrdersRead) && permissions.Contains(Permissions.ShiftsRead);
    }
}

public sealed class MapRealtimeAuthorizationHandler(MapRealtimeAccess access, IHostEnvironment environment,
    IOptions<IdentityOptions> identity) : AuthorizationHandler<MapRealtimeRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, MapRealtimeRequirement requirement)
    {
        if (context.Resource is not HttpContext http || !ValidOrigin(http)
            || !Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
            || !Guid.TryParse(http.Request.RouteValues["tenantId"]?.ToString(), out var tenantId)
            || !Guid.TryParse(http.Request.Query["unitId"], out var unitId)
            || context.User.FindFirstValue(identity.Value.ClaimsIdentity.SecurityStampClaimType) is not { Length: > 0 } stamp) return;
        var viewer = new MapViewer(userId, tenantId, unitId, stamp);
        if (!await access.AllowedAsync(viewer, http.RequestAborted)) return;
        http.Items[typeof(MapViewer)] = viewer;
        context.Succeed(requirement);
    }

    private bool ValidOrigin(HttpContext http)
    {
        var value = http.Request.Headers.Origin.ToString();
        if (value.Length == 0) return true; // Non-browser clients still require authentication.
        if (!Uri.TryCreate(value, UriKind.Absolute, out var origin) || origin.AbsolutePath != "/"
            || origin.Query.Length != 0 || origin.Fragment.Length != 0 || origin.UserInfo.Length != 0) return false;
        var authority = origin.GetLeftPart(UriPartial.Authority);
        return authority.Equals($"{http.Request.Scheme}://{http.Request.Host}", StringComparison.OrdinalIgnoreCase)
            || environment.IsDevelopment() && authority == "https://localhost:5173";
    }
}
