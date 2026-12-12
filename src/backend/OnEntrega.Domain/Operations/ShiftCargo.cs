using OnEntrega.Domain.Access;

namespace OnEntrega.Domain.Operations;

public sealed class ShiftCargoBalance : ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid ShiftId { get; set; }
    public Guid UnitId { get; set; }
    public Guid ProductId { get; set; }
    public int FullQuantity { get; set; }
    public int EmptyQuantity { get; set; }
    public long Version { get; set; }
}

public sealed class ShiftCargoMovement : ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid Id { get; set; }
    public Guid ShiftId { get; set; }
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
    // One stock movement with the same ID records the opposite side of this transfer.
    public Guid? StockMovementId { get; set; }
    public Guid? DispatchId { get; set; }
    public Guid? TransferId { get; set; }
    public Guid? CounterpartShiftId { get; set; }
    public DateTimeOffset OccurredAt { get; set; } = new(DateTime.UtcNow.Ticks / 10 * 10, TimeSpan.Zero);
}

public sealed class ShiftCargoTransfer : ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid Id { get; set; }
    public Guid UnitId { get; set; }
    public Guid ProductId { get; set; }
    public Guid FromShiftId { get; set; }
    public Guid ToShiftId { get; set; }
    public int FullQuantity { get; set; }
    public int EmptyQuantity { get; set; }
    public required string Reason { get; set; }
    public required string RequestHash { get; set; }
    public Guid ActorMembershipId { get; set; }
    public DateTimeOffset OccurredAt { get; set; } = new(DateTime.UtcNow.Ticks / 10 * 10, TimeSpan.Zero);
}
