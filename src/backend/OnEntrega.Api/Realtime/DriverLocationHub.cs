using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Domain.Access;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Realtime;

public sealed record LocationSender(Guid UserId, Guid TenantId, Guid ShiftId, string SecurityStamp);
public sealed record PositionReceipt(bool Accepted, int RetryAfterMilliseconds = 0);
public sealed class DriverLocationRequirement : IAuthorizationRequirement;

public sealed class DriverLocationAccess(AppDbContext db, TenantContext tenant)
{
    // Caller owns a fresh RLS transaction. Never trust permissions captured when the socket opened.
    public async Task<bool> PrepareAsync(LocationSender sender, CancellationToken ct)
    {
        if (!await db.Users.AsNoTracking().AnyAsync(u => u.Id == sender.UserId && u.IsActive
            && u.SecurityStamp == sender.SecurityStamp, ct)) return false;
        var member = await db.Memberships.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(
            m => m.TenantId == sender.TenantId && m.UserId == sender.UserId && m.IsActive, ct);
        if (member is null) return false;
        await TenantTransaction.SelectTenantAsync(db, tenant, sender.TenantId, sender.UserId, ct);
        if (!await db.Tenants.AnyAsync(t => t.IsActive, ct)) return false;
        var units = await db.MembershipUnits.Where(m => m.MembershipId == member.Id).Select(m => m.UnitId).ToArrayAsync(ct);
        var permissions = await (from role in db.MembershipRoles
                                 join permission in db.RolePermissions on role.RoleId equals permission.RoleId
                                 where role.MembershipId == member.Id select permission.Permission).Distinct().ToArrayAsync(ct);
        tenant.SetMembership(member.Id, member.AllUnits, units, permissions);
        return tenant.HasPermission(Permissions.ShiftsOperate) && await db.OperationalShifts.AnyAsync(s =>
            s.Id == sender.ShiftId && s.DriverUserId == sender.UserId && s.MembershipId == member.Id
            && s.Status != "closed" && (member.AllUnits || units.Contains(s.UnitId)), ct);
    }
}

public sealed class DriverLocationAuthorizationHandler(DriverLocationAccess access, AppDbContext db,
    IOptions<IdentityOptions> identity) : AuthorizationHandler<DriverLocationRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, DriverLocationRequirement requirement)
    {
        if (context.Resource is not HttpContext http
            || (http.Request.Headers.Origin.Count != 0 && http.Request.Headers.Origin.ToString() != $"{http.Request.Scheme}://{http.Request.Host}")
            || !Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
            || !Guid.TryParse(http.Request.RouteValues["tenantId"]?.ToString(), out var tenantId)
            || !Guid.TryParse(http.Request.RouteValues["shiftId"]?.ToString(), out var shiftId)
            || context.User.FindFirstValue(identity.Value.ClaimsIdentity.SecurityStampClaimType) is not { Length: > 0 } stamp) return;
        var sender = new LocationSender(userId, tenantId, shiftId, stamp);
        await using var tx = await TenantTransaction.BeginAsync(db, userId, http.RequestAborted);
        if (!await access.PrepareAsync(sender, http.RequestAborted)) return;
        http.Items[typeof(LocationSender)] = sender;
        context.Succeed(requirement);
    }
}

// Partitioned globally by user, so opening more sockets does not bypass the message limit.
public sealed class DriverLocationLimits : IDisposable
{
    private readonly PartitionedRateLimiter<Guid> limiter = PartitionedRateLimiter.Create<Guid, Guid>(user =>
        RateLimitPartition.GetTokenBucketLimiter(user, _ => new TokenBucketRateLimiterOptions
        { TokenLimit = 10, TokensPerPeriod = 1, ReplenishmentPeriod = TimeSpan.FromSeconds(1), QueueLimit = 0, AutoReplenishment = true }));
    public RateLimitLease Acquire(Guid user) => limiter.AttemptAcquire(user);
    public void Dispose() => limiter.Dispose();
}

public sealed class DriverLocationHub(IServiceScopeFactory scopes, DriverLocationLimits limits, DriverLocationSubscriptions subscriptions) : Hub
{
    public const string Path = "/api/v1/tenants/{tenantId:guid}/shifts/{shiftId:guid}/location-live";

    public override Task OnConnectedAsync()
    {
        if (Context.GetHttpContext()?.Items[typeof(LocationSender)] is LocationSender sender) subscriptions.Add(Context.ConnectionId, sender);
        else Context.Abort();
        return base.OnConnectedAsync();
    }
    public override Task OnDisconnectedAsync(Exception? exception)
    {
        subscriptions.Remove(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }

    public async Task<PositionReceipt> ReportPosition(ReportPositionRequest request)
    {
        if (Context.GetHttpContext()?.Items[typeof(LocationSender)] is not LocationSender sender)
            throw new HubException("location_access_denied");
        using var lease = limits.Acquire(sender.UserId);
        if (!lease.IsAcquired) return new(false, 1000);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tenant = scope.ServiceProvider.GetRequiredService<TenantContext>();
        var updates = scope.ServiceProvider.GetRequiredService<MapPositionUpdates>();
        var ct = Context.ConnectionAborted;
        (int Status, bool Accepted) result;
        await using (var tx = await TenantTransaction.BeginAsync(db, sender.UserId, ct))
        {
            if (!await scope.ServiceProvider.GetRequiredService<DriverLocationAccess>().PrepareAsync(sender, ct))
                throw new HubException("location_access_denied");
            result = await PositionReports.WriteAsync(sender.ShiftId, request, db, tenant, updates, ct);
            if (result.Status != 200) throw new HubException(result.Status == 400 ? "location_invalid" : "location_access_denied");
            await tx.CommitAsync(ct);
        }
        await updates.PublishCommittedAsync();
        return new(result.Accepted);
    }
}
