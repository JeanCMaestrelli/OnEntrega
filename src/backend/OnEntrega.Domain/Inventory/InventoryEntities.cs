using OnEntrega.Domain.Access;

namespace OnEntrega.Domain.Inventory;

public sealed class UnitStockBalance : ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid UnitId { get; set; }
    public Guid ProductId { get; set; }
    public int FullQuantity { get; set; }
    public int EmptyQuantity { get; set; }
    public long Version { get; set; }
}

public sealed class UnitStockMovement : ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid Id { get; set; }
    public Guid UnitId { get; set; }
    public Guid ProductId { get; set; }
    public required string Kind { get; set; }
    public int FullDelta { get; set; }
    public int EmptyDelta { get; set; }
    public int FullAfter { get; set; }
    public int EmptyAfter { get; set; }
    public required string Reason { get; set; }
    public required string RequestHash { get; set; }
    public Guid ActorMembershipId { get; set; }
    // PostgreSQL stores microseconds; preserve identical timestamps on first response and replay.
    public DateTimeOffset OccurredAt { get; set; } = new(DateTime.UtcNow.Ticks / 10 * 10, TimeSpan.Zero);
}
