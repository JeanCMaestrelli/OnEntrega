using OnEntrega.Domain.Access;

namespace OnEntrega.Domain.Customers;

public sealed class Customer : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public required string Name { get; set; }
    public required string PhoneNumber { get; set; }
    public string? Notes { get; set; }
    public bool AllowPayLater { get; set; }
    public bool AllowContainerReturnLater { get; set; }
    public long ContainerPolicyVersion { get; set; } = 1;
    public long CreditPolicyVersion { get; set; } = 1;
    public bool IsActive { get; set; } = true;
    public long Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class CustomerAddress : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid CustomerId { get; set; }
    public required string Label { get; set; }
    public required string PostalCode { get; set; }
    public required string Street { get; set; }
    public required string Number { get; set; }
    public required string Neighborhood { get; set; }
    public required string City { get; set; }
    public required string State { get; set; }
    public string? Complement { get; set; }
    public string? Reference { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? LocationProvider { get; set; }
    public DateTimeOffset? LocationConfirmedAt { get; set; }
    public bool IsPrimary { get; set; }
    public bool IsActive { get; set; } = true;
}
