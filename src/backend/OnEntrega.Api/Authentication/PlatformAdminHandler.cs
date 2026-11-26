using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using OnEntrega.Infrastructure.Authentication;

namespace OnEntrega.Api.Authentication;

public sealed class PlatformAdminRequirement : IAuthorizationRequirement;

public sealed class PlatformAdminHandler(UserManager<AppUser> users)
    : AuthorizationHandler<PlatformAdminRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context,
        PlatformAdminRequirement requirement)
    {
        var user = await users.GetUserAsync(context.User);
        if (user is { IsActive: true, IsPlatformAdmin: true }) context.Succeed(requirement);
    }
}
