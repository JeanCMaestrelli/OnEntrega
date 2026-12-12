using OnEntrega.Domain.Access;

namespace OnEntrega.Domain.Customers;

public sealed class ContainerDebt : ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid Id { get; set; }
    public Guid CustomerId { get; set; }
    public Guid UnitId { get; set; }
    public Guid ProductId { get; set; }
    public Guid? DispatchId { get; set; }
    public int Quantity { get; set; }
    public int ReturnedQuantity { get; set; }
    public long Version { get; set; } = 1;
    public long PolicyVersion { get; set; }
    public string? Reference { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = new(DateTime.UtcNow.Ticks / 10 * 10, TimeSpan.Zero);
}

public sealed class ContainerLedgerEntry : ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid Id { get; set; }
    public Guid DebtId { get; set; }
    public required string Kind { get; set; }
    public int Quantity { get; set; }
    public int PendingAfter { get; set; }
    public required string Reason { get; set; }
    public required string RequestHash { get; set; }
    public Guid ActorMembershipId { get; set; }
    public required string ActorName { get; set; }
    public Guid? StockMovementId { get; set; }
    public Guid? ShiftCargoMovementId { get; set; }
    public DateTimeOffset OccurredAt { get; set; } = new(DateTime.UtcNow.Ticks / 10 * 10, TimeSpan.Zero);
}
