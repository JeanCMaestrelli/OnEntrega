using System.ComponentModel.DataAnnotations;

namespace OnEntrega.Contracts.V1;

public sealed record CreateContainerDebtRequest(Guid OperationId, Guid UnitId, Guid ProductId,
    [property: Range(1, int.MaxValue)] int Quantity,
    [property: Required, StringLength(500, MinimumLength = 3)] string Reason,
    [property: StringLength(160)] string? Reference = null);
public sealed record ReturnContainersRequest(Guid OperationId, [property: Range(1, int.MaxValue)] int Quantity,
    [property: Required, StringLength(500, MinimumLength = 3)] string Reason,
    [property: Range(1, long.MaxValue)] long ExpectedVersion);
public sealed record ContainerDebtResponse(Guid Id, Guid ProductId, string ProductName, string ProductCode,
    int Quantity, int ReturnedQuantity, int PendingQuantity, string Status, long Version, string? Reference, DateTimeOffset CreatedAt);
public sealed record ContainerBalanceResponse(Guid ProductId, string ProductName, long Quantity, long ReturnedQuantity, long PendingQuantity);
public sealed record ContainerDebtPage(ContainerDebtResponse[] Items, int Total, int Page, int PageSize, ContainerBalanceResponse[] Balances);
public sealed record ContainerEntryResponse(Guid Id, Guid DebtId, Guid ProductId, string ProductName, string Kind,
    int Quantity, int PendingAfter, string Reason, string? Reference, string ActorName, DateTimeOffset OccurredAt, Guid? StockMovementId);
public sealed record ContainerEntryPage(ContainerEntryResponse[] Items, int Total, int Page, int PageSize);
