using System.ComponentModel.DataAnnotations;

namespace OnEntrega.Contracts.V1;

public sealed record CreateProductRequest(
    [property: Required, StringLength(40), RegularExpression("^[A-Z0-9][A-Z0-9._-]{0,39}$")] string Code,
    [property: Required, StringLength(160, MinimumLength = 2)] string Name,
    decimal? ExchangePrice, decimal? FullContainerPrice, decimal? EmptyContainerPrice, bool IsActive = true,
    [property: Required, RegularExpression("^(container|standard)$")] string Kind = "container", decimal? UnitPrice = null);
public sealed record UpdateProductRequest(
    [property: Required, StringLength(40), RegularExpression("^[A-Z0-9][A-Z0-9._-]{0,39}$")] string Code,
    [property: Required, StringLength(160, MinimumLength = 2)] string Name,
    decimal? ExchangePrice, decimal? FullContainerPrice, decimal? EmptyContainerPrice,
    bool IsActive, [property: Range(1, long.MaxValue)] long ExpectedVersion,
    [property: Required, RegularExpression("^(container|standard)$")] string Kind = "container", decimal? UnitPrice = null);
public sealed record ProductResponse(Guid Id, string Code, string Name,
    decimal? ExchangePrice, decimal? FullContainerPrice, decimal? EmptyContainerPrice, bool IsActive, long Version,
    string Kind = "container", decimal? UnitPrice = null);
public sealed record ProductPage(ProductResponse[] Items, int Total, int Page, int PageSize);
