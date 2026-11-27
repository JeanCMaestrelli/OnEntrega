using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OnEntrega.Contracts.V1;
using OnEntrega.Infrastructure.Authentication;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Endpoints;

public static class SessionEndpoints
{
    public static void MapSessionEndpoints(this WebApplication app)
    {
        app.MapGet("/api/v1/me", Me).RequireAuthorization();
        app.MapGet("/api/v1/me/active-shift", ShiftEndpoints.ActiveReference).RequireAuthorization();
        app.MapGet("/api/v1/platform/tenants", ListTenants).RequireAuthorization("PlatformAdmin");
        app.MapGet("/api/v1/platform/users", ListUsers).RequireAuthorization("PlatformAdmin");
        app.MapGet("/api/v1/platform/team", ListPlatformTeam).RequireAuthorization("PlatformAdmin");
    }

    private static async Task<IResult> Me(HttpContext http, AppDbContext db,
        UserManager<AppUser> users, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        var user = (await users.GetUserAsync(http.User))!;
        await using var tx = await TenantTransaction.BeginAsync(db, user.Id, ct);
        // RLS authorizes discovery of the authenticated user's own active memberships and tenant names.
        var tenants = await (from member in db.Memberships.IgnoreQueryFilters().AsNoTracking()
                             join company in db.Tenants.IgnoreQueryFilters().AsNoTracking() on member.TenantId equals company.Id
                             where member.UserId == user.Id && member.IsActive && company.IsActive
                             orderby company.Name
                             select new TenantSummary(company.Id, company.Name, company.IsActive, company.LegalName)).ToArrayAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new MeResponse(user.Id, user.Email!, user.IsPlatformAdmin, tenants, user.Name, user.PhoneNumber));
    }

    private static async Task<IResult> ListTenants(HttpContext http, AppDbContext db, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        var actor = Guid.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        await using var tx = await TenantTransaction.BeginAsync(db, actor, ct);
        // The platform policy permits commercial tenant metadata only, not operational tables.
        var tenants = await db.Tenants.IgnoreQueryFilters().AsNoTracking().OrderBy(t => t.Name)
            .Select(t => new TenantSummary(t.Id, t.Name, t.IsActive, t.LegalName)).ToArrayAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(tenants);
    }

    private static async Task<IResult> ListUsers(HttpContext http, AppDbContext db, string? search,
        Guid? tenantId, bool? unassigned, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        var actor = Guid.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        await using var tx = await TenantTransaction.BeginAsync(db, actor, ct);
        var memberships = db.Memberships.IgnoreQueryFilters().AsNoTracking().Where(m => m.IsActive);
        var query = db.Users.AsNoTracking().Where(u => u.IsActive && !u.IsPlatformAdmin);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToUpperInvariant();
            var phoneTerm = new string(search.Where(char.IsDigit).ToArray());
            query = query.Where(u => (u.Name != null && u.Name.ToUpper().Contains(term))
                || (phoneTerm.Length > 0 && u.PhoneNumber != null && u.PhoneNumber.Contains(phoneTerm)));
        }
        if (tenantId.HasValue)
            query = query.Where(u => memberships.Any(m => m.UserId == u.Id && m.TenantId == tenantId.Value));
        if (unassigned == true)
            query = query.Where(u => !memberships.Any(m => m.UserId == u.Id));
        var users = await query.OrderBy(u => u.Name).ThenBy(u => u.PhoneNumber).ThenBy(u => u.Id).Take(100)
            .Select(u => new UserResponse(u.Id, u.Name == null || u.PhoneNumber == null ? u.Email : null, u.Name, u.PhoneNumber)).ToArrayAsync(ct);
        var ids = users.Select(u => u.Id).ToArray();
        // Only membership/company directory metadata is exposed, never roles or operational data.
        var links = await (from member in memberships
                           join company in db.Tenants.IgnoreQueryFilters().AsNoTracking() on member.TenantId equals company.Id
                           where ids.Contains(member.UserId)
                           orderby company.Name, company.Id
                           select new { member.UserId, Company = new TenantSummary(company.Id, company.Name, company.IsActive, company.LegalName) })
            .ToArrayAsync(ct);
        var byUser = links.ToLookup(l => l.UserId, l => l.Company);
        await tx.CommitAsync(ct);
        return Results.Ok(users.Select(u => new PlatformUserResponse(u.Id, u.Email, byUser[u.Id].ToArray(), u.Name, u.PhoneNumber)));
    }

    private static async Task<IResult> ListPlatformTeam(HttpContext http, AppDbContext db, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        return Results.Ok(await db.Users.AsNoTracking().Where(u => u.IsPlatformAdmin).OrderBy(u => u.Email)
            .Select(u => new PlatformMemberResponse(u.Id, u.Email!, u.IsActive)).ToArrayAsync(ct));
    }
}
