using Microsoft.AspNetCore.Identity;

namespace OnEntrega.Infrastructure.Authentication;

public sealed class AppUser : IdentityUser<Guid>
{
    public string? Name { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsPlatformAdmin { get; set; }
}
