using OnEntrega.Domain.Access;

namespace OnEntrega.Domain.Catalog;

public sealed class Product : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
    public string Kind { get; set; } = "container";
    public decimal? UnitPrice { get; set; }
    // Null disables a sale mode. Full/empty are stock conditions, not separate products.
    public decimal? ExchangePrice { get; set; }
    public decimal? FullContainerPrice { get; set; }
    public decimal? EmptyContainerPrice { get; set; }
    public bool IsActive { get; set; } = true;
    public long Version { get; set; } = 1;
}
