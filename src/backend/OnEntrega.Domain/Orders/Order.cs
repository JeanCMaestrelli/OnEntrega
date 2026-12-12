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
    public double? DestinationLatitude { get; set; }
    public double? DestinationLongitude { get; set; }
    public string? DestinationProvider { get; set; }
    public DateTimeOffset? DestinationConfirmedAt { get; set; }
    public long DestinationVersion { get; set; }
    public required string Source { get; set; }
    public required string PaymentTiming { get; set; }
    public required string PaymentMethod { get; set; }
    public bool AllowPayLaterSnapshot { get; set; }
    public long CreditPolicyVersion { get; set; }
    public bool AllowContainerReturnLaterSnapshot { get; set; }
    public long ContainerPolicyVersion { get; set; }
    public string? Notes { get; set; }
    public string Status { get; set; } = "pending";
    public Guid? AssignedShiftId { get; set; }
    public Guid? AssignedByMembershipId { get; set; }
    public DateTimeOffset? AssignedAt { get; set; }
    public string? AssignedDriverName { get; set; }
    public string? AssignedVehicleName { get; set; }
    public string? AssignedVehiclePlate { get; set; }
    public decimal Total { get; set; }
    public long Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; } = new(DateTime.UtcNow.Ticks / 10 * 10, TimeSpan.Zero);
    public DateTimeOffset UpdatedAt { get; set; } = new(DateTime.UtcNow.Ticks / 10 * 10, TimeSpan.Zero);
    public DateTimeOffset? CancelledAt { get; set; }
    public DateTimeOffset? DeliveredAt { get; set; }
    public string? CancellationReason { get; set; }
    public List<OrderItem> Items { get; set; } = [];
    public List<OrderDispatch> Dispatches { get; set; } = [];
}

public sealed class OrderDispatch : ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid Id { get; set; }
    public Guid OrderId { get; set; }
    public Guid UnitId { get; set; }
    public int Number { get; set; }
    public Guid ShiftId { get; set; }
    public Guid ActorMembershipId { get; set; }
    public required string DriverName { get; set; }
    public required string VehicleName { get; set; }
    public required string VehiclePlate { get; set; }
    public DateTimeOffset AssignedAt { get; set; }
    public string Status { get; set; } = "assigned";
    public long Version { get; set; } = 1;
    public DateTimeOffset? WithdrawnAt { get; set; }
    public string? WithdrawalReason { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? StartedOnDeviceAt { get; set; }
    public DateTimeOffset? DeliveredAt { get; set; }
    public DateTimeOffset? DeliveredOnDeviceAt { get; set; }
    public decimal DeliveredAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public string? PaymentMethod { get; set; }
    public List<OrderDispatchItem> Items { get; set; } = [];
}

public sealed class OrderDispatchItem : ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid OrderId { get; set; }
    public Guid DispatchId { get; set; }
    public Guid OrderItemId { get; set; }
    public Guid ProductId { get; set; }
    public required string ProductName { get; set; }
    public required string ProductCode { get; set; }
    public required string Mode { get; set; }
    public long ProductVersion { get; set; }
    public decimal UnitPrice { get; set; }
    public int Position { get; set; }
    public int Quantity { get; set; }
    public int DeferredContainerQuantity { get; set; }
    public int? DeliveredQuantity { get; set; }
    public int? CollectedQuantity { get; set; }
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
    public string? Reason { get; set; }
    public Guid ActorMembershipId { get; set; }
    public required string ActorName { get; set; }
    public required string RequestHash { get; set; }
    public required string SnapshotJson { get; set; }
    public DateTimeOffset OccurredAt { get; set; } = new(DateTime.UtcNow.Ticks / 10 * 10, TimeSpan.Zero);
}
