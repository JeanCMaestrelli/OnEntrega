using OnEntrega.Domain.Access;

namespace OnEntrega.Domain.Operations;

// Operational ordering only; the immutable dispatch history and cargo reservation order stay unchanged.
public sealed class ShiftItineraryStop : ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid UnitId { get; set; }
    public Guid ShiftId { get; set; }
    public Guid DispatchId { get; set; }
    public int Position { get; set; }
}
