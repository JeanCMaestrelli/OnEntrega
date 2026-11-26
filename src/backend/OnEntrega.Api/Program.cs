using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnEntrega.Api.Authentication;
using OnEntrega.Api.Endpoints;
using OnEntrega.Api.Security;
using OnEntrega.Application.Access;
using OnEntrega.Infrastructure.Authentication;
using OnEntrega.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);
var connection = builder.Configuration.GetConnectionString("Database")
    ?? throw new InvalidOperationException("Configure ConnectionStrings__Database com a credencial limitada da aplicação.");

builder.Services.AddScoped<TenantContext>();
builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connection));
builder.Services.AddIdentityApiEndpoints<AppUser>(o =>
{
    o.User.RequireUniqueEmail = false; // Company identities use a unique phone username; platform accounts use email.
    o.Password.RequiredLength = 12;
    o.Lockout.MaxFailedAccessAttempts = 5;
    o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
}).AddEntityFrameworkStores<AppDbContext>();
builder.Services.ConfigureApplicationCookie(o =>
{
    o.Cookie.Name = "OnEntrega.Session";
    o.Cookie.HttpOnly = true;
    o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = 401; return Task.CompletedTask; };
    o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = 403; return Task.CompletedTask; };
});
builder.Services.AddAntiforgery(o =>
{
    o.HeaderName = "X-CSRF-TOKEN";
    o.Cookie.Name = "OnEntrega.Antiforgery";
    o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    o.Cookie.SameSite = SameSiteMode.Strict;
});
builder.Services.AddAuthorization(o => o.AddPolicy("PlatformAdmin",
    p => p.RequireAuthenticatedUser().AddRequirements(new PlatformAdminRequirement())));
builder.Services.AddScoped<IAuthorizationHandler, PlatformAdminHandler>();
builder.Services.AddProblemDetails();
var protection = builder.Services.AddDataProtection().SetApplicationName("OnEntrega");
if (builder.Environment.IsEnvironment("Testing"))
    protection.UseEphemeralDataProtectionProvider();
else
{
    protection.PersistKeysToFileSystem(new DirectoryInfo(builder.Configuration["DataProtection:KeyPath"]
        ?? Path.Combine(builder.Environment.ContentRootPath, ".data-protection")));
    if (OperatingSystem.IsWindows()) protection.ProtectKeysWithDpapi();
}
builder.Services.AddOpenApi();
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 5, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
        }));
});

var app = builder.Build();
await DatabaseSafety.VerifyRuntimeRoleAsync(connection);
if (args.Contains("--bootstrap-admin", StringComparer.Ordinal))
{
    await BootstrapAdmin.RunAsync(app.Services, app.Configuration);
    return;
}
await BootstrapAdmin.EnsureConfiguredAsync(app.Services, app.Configuration);

app.UseExceptionHandler();
app.UseSecurityHeaders();
if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing")) app.UseHsts();
app.UseHttpsRedirection();
app.UseAuthentication();
app.Use(async (ctx, next) =>
{
    if (ctx.User.Identity?.IsAuthenticated == true)
    {
        var users = ctx.RequestServices.GetRequiredService<UserManager<AppUser>>();
        var user = await users.GetUserAsync(ctx.User);
        if (user is null || !user.IsActive)
        {
            // End a stale cookie session before CSRF/login so another account can sign in.
            // Protected endpoints still reject the now-anonymous principal through authorization.
            await ctx.SignOutAsync(IdentityConstants.ApplicationScheme);
            ctx.User = new ClaimsPrincipal(new ClaimsIdentity());
        }
    }
    var unsafeMethod = !HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method)
        && !HttpMethods.IsOptions(ctx.Request.Method);
    var validBearer = unsafeMethod && ctx.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
        && (await ctx.AuthenticateAsync(IdentityConstants.BearerScheme)).Succeeded;
    if (unsafeMethod && !validBearer)
    {
        try { await ctx.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(ctx); }
        catch (AntiforgeryValidationException)
        {
            await Results.Problem(statusCode: 400, title: "Token de proteção da requisição inválido.")
                .ExecuteAsync(ctx);
            return;
        }
    }
    await next(ctx);
});
app.UseAuthorization();
app.UseRateLimiter();

app.MapGet("/health/live", () => Results.Ok(new { status = "alive" })).AllowAnonymous();
app.MapGet("/api/v1/auth/csrf", (HttpContext ctx, IAntiforgery antiforgery) =>
{
    ctx.Response.Headers.CacheControl = "no-store";
    return Results.Ok(new { token = antiforgery.GetAndStoreTokens(ctx).RequestToken });
}).AllowAnonymous();
var identity = app.MapGroup("/api/v1/auth").RequireRateLimiting("auth").MapIdentityApi<AppUser>();
// Registration creates identities only and is restricted to the platform operator.
identity.Add(endpoint =>
{
    if (endpoint is RouteEndpointBuilder route && route.RoutePattern.RawText?.EndsWith("/register", StringComparison.Ordinal) == true)
        endpoint.Metadata.Add(new AuthorizeAttribute("PlatformAdmin"));
});
app.MapPost("/api/v1/auth/logout", async (SignInManager<AppUser> signIn) =>
{
    await signIn.SignOutAsync();
    return Results.NoContent();
}).RequireAuthorization();
app.MapAccessEndpoints();
app.MapSessionEndpoints();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapFallback(async context =>
{
    var index = Path.Combine(app.Environment.ContentRootPath, "wwwroot", "index.html");
    if (context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/health")
        || !File.Exists(index))
    {
        context.Response.StatusCode = 404;
        return;
    }
    context.Response.ContentType = "text/html; charset=utf-8";
    await context.Response.SendFileAsync(index);
});
if (app.Environment.IsDevelopment()) app.MapOpenApi();

await app.RunAsync();
public partial class Program;
