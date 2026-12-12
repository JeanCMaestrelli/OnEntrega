using OnEntrega.Domain.Access;

namespace OnEntrega.Domain.Customers;

// Subsequent receipts do not rewrite what the driver received on a completed trip.
public sealed class OrderPayment : ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid Id { get; set; }
    public Guid UnitId { get; set; }
    public Guid OrderId { get; set; }
    public decimal Amount { get; set; }
    public string Method { get; set; } = "";
    public string Notes { get; set; } = "";
    public string RequestHash { get; set; } = "";
    public Guid ActorMembershipId { get; set; }
    public string ActorName { get; set; } = "";
    public DateTimeOffset ReceivedAt { get; set; } = DateTimeOffset.UtcNow;
}
