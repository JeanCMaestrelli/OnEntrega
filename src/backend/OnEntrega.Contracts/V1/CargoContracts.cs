namespace OnEntrega.Contracts.V1;

public sealed record CargoBalanceResponse(Guid ProductId, string Code, string Name,
    int FullQuantity, int EmptyQuantity, long Version, long ReservedFull = 0, long ReservedEmpty = 0, string ProductKind = "container");
public sealed record CargoMovementResponse(Guid Id, Guid ProductId, string ProductName, string Kind,
    int FullDelta, int EmptyDelta, int FullAfter, int EmptyAfter, string Reason, string ActorName, DateTimeOffset OccurredAt, string ProductKind = "container");
public sealed record CargoResponse(CargoBalanceResponse[] Balances, CargoMovementResponse[] Movements,
    int Total, int Page, int PageSize);
public sealed record TransferCargoRequest(Guid OperationId, Guid ProductId, string Kind,
    int FullQuantity, int EmptyQuantity, string Reason, long ExpectedCargoVersion, long ExpectedStockVersion);
// Full containers go from source to destination; collected empties go back to source.
public sealed record ReplenishCargoRequest(Guid OperationId, Guid ToShiftId, Guid ProductId,
    int FullQuantity, int EmptyQuantity, string Reason, long ExpectedFromVersion, long ExpectedToVersion);
