using System.ComponentModel.DataAnnotations;

namespace OnEntrega.Contracts.V1;

public sealed record StockBalanceResponse(Guid ProductId, string Code, string Name, bool ProductIsActive,
    int FullQuantity, int EmptyQuantity, long Version, string ProductKind = "container");
public sealed record StockBalancePage(StockBalanceResponse[] Items, int Total, int Page, int PageSize);
public sealed record CreateStockMovementRequest(Guid OperationId, Guid UnitId, Guid ProductId,
    [property: Required, RegularExpression("^(entry|exit|count)$")] string Kind,
    [property: Range(0, int.MaxValue)] int FullQuantity, [property: Range(0, int.MaxValue)] int EmptyQuantity,
    [property: Required, StringLength(500, MinimumLength = 3)] string Reason,
    [property: Range(0, long.MaxValue)] long ExpectedVersion);
public sealed record StockMovementResponse(Guid Id, Guid UnitId, Guid ProductId, string ProductName, string Kind,
    int FullDelta, int EmptyDelta, int FullAfter, int EmptyAfter, string Reason, string ActorName, DateTimeOffset OccurredAt, string ProductKind = "container");
public sealed record StockMovementPage(StockMovementResponse[] Items, int Total, int Page, int PageSize);
