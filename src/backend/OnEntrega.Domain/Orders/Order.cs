using OnEntrega.Domain.Access;

namespace OnEntrega.Domain.Orders;

public sealed class Order : ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid Id { get; set; }
    public long Number { get; set; }
    public Guid UnitId { get; set; }
    public Guid CustomerId { get; set; }
    public Guid CustomerAddressId { get; set; }
    public required string CustomerName { get; set; }
    public required string CustomerPhoneNumber { get; set; }
    public OrderAddress Address { get; set; } = new();
    public required string Source { get; set; }
    public required string PaymentTiming { get; set; }
    public required string PaymentMethod { get; set; }
    public bool AllowPayLaterSnapshot { get; set; }
    public long CreditPolicyVersion { get; set; }
    public bool AllowContainerReturnLaterSnapshot { get; set; }
    public long ContainerPolicyVersion { get; set; }
    public string? Notes { get; set; }
    public string Status { get; set; } = "pending";
    public decimal Total { get; set; }
    public long Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; } = new(DateTime.UtcNow.Ticks / 10 * 10, TimeSpan.Zero);
    public DateTimeOffset UpdatedAt { get; set; } = new(DateTime.UtcNow.Ticks / 10 * 10, TimeSpan.Zero);
    public DateTimeOffset? CancelledAt { get; set; }
    public string? CancellationReason { get; set; }
    public List<OrderItem> Items { get; set; } = [];
}

public sealed class OrderAddress
{
    public string Label { get; set; } = "";
    public string PostalCode { get; set; } = "";
    public string Street { get; set; } = "";
    public string Number { get; set; } = "";
    public string Neighborhood { get; set; } = "";
    public string City { get; set; } = "";
    public string State { get; set; } = "";
    public string? Complement { get; set; }
    public string? Reference { get; set; }
}

public sealed class OrderItem : ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrderId { get; set; }
    public Guid ProductId { get; set; }
    public int Position { get; set; }
    public required string ProductName { get; set; }
    public required string ProductCode { get; set; }
    public long ProductVersion { get; set; }
    public required string Mode { get; set; }
    public int Quantity { get; set; }
    public int DeferredContainerQuantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineTotal { get; set; }
}

public sealed class OrderEvent : ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid Id { get; set; }
    public Guid OrderId { get; set; }
    public long Version { get; set; }
    public required string Kind { get; set; }
    public Guid ActorMembershipId { get; set; }
    public required string ActorName { get; set; }
    public required string RequestHash { get; set; }
    public required string SnapshotJson { get; set; }
    public DateTimeOffset OccurredAt { get; set; } = new(DateTime.UtcNow.Ticks / 10 * 10, TimeSpan.Zero);
}
