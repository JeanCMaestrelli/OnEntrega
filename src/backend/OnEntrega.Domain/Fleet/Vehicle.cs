using OnEntrega.Domain.Access;

namespace OnEntrega.Domain.Fleet;

public sealed class Vehicle : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid UnitId { get; set; }
    public required string Name { get; set; }
    public required string Plate { get; set; }
    public required string Type { get; set; }
    public bool IsActive { get; set; } = true;
    public long Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
