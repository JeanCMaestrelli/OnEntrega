using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using OnEntrega.Application.Access;
using OnEntrega.Infrastructure.Persistence;
using OnEntrega.Api.Realtime;

namespace OnEntrega.Api.Tenancy;

public sealed class TenantScopeFilter(AppDbContext db, TenantContext tenant, MapPositionUpdates updates) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
    {
        var http = invocation.HttpContext;
        var ct = http.RequestAborted;
        if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Results.Unauthorized();
        if (!Guid.TryParse(http.Request.RouteValues["tenantId"]?.ToString(), out var tenantId))
            return Results.NotFound();

        object? result;
        var committed = false;
        await using (var tx = await TenantTransaction.BeginAsync(db, userId, ct))
        {
            // This is the only pre-tenant membership lookup. RLS permits only the authenticated user's own memberships.
            var membership = await db.Memberships.IgnoreQueryFilters().AsNoTracking()
                .SingleOrDefaultAsync(m => m.TenantId == tenantId && m.UserId == userId && m.IsActive, ct);
            if (membership is null) return Results.NotFound();

            await TenantTransaction.SelectTenantAsync(db, tenant, tenantId, userId, ct);
            if (!await db.Tenants.AnyAsync(t => t.IsActive, ct)) return Results.NotFound();

            var units = await db.MembershipUnits.Where(m => m.MembershipId == membership.Id)
                .Select(m => m.UnitId).ToArrayAsync(ct);
            var permissions = await (from role in db.MembershipRoles
                                     join permission in db.RolePermissions on role.RoleId equals permission.RoleId
                                     where role.MembershipId == membership.Id
                                     select permission.Permission).Distinct().ToArrayAsync(ct);
            tenant.SetMembership(membership.Id, membership.AllUnits, units, permissions);
            result = await next(invocation);
            if (result is not IStatusCodeHttpResult status || status.StatusCode is null or < 400)
            {
                await tx.CommitAsync(ct);
                committed = true;
            }
        }
        // Release the transaction/pooled connection before authorizing live recipients.
        if (committed) await updates.PublishCommittedAsync();
        return result;
    }
}

public sealed class PermissionFilter(string permission) : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
        => context.HttpContext.RequestServices.GetRequiredService<TenantContext>().HasPermission(permission)
            ? next(context) : ValueTask.FromResult<object?>(Results.Forbid());
}
