using System.ComponentModel.DataAnnotations;

namespace OnEntrega.Contracts.V1;

public sealed record OrderItemRequest(Guid ProductId,
    [property: Required, RegularExpression("^(exchange|full_container|empty_container)$")] string Mode,
    [property: Range(1, int.MaxValue)] int Quantity,
    [property: Range(0, int.MaxValue)] int DeferredContainerQuantity,
    [property: Range(1, long.MaxValue)] long ExpectedProductVersion);
public sealed record OrderDetailsRequest(Guid UnitId, Guid CustomerId, Guid CustomerAddressId,
    [property: Required, RegularExpression("^(phone|whatsapp|other)$")] string Source,
    [property: Required, RegularExpression("^(on_delivery|later)$")] string PaymentTiming,
    [property: Required, RegularExpression("^(cash|card|pix|unspecified)$")] string PaymentMethod,
    [property: Required, MinLength(1), MaxLength(50)] OrderItemRequest[] Items,
    [property: StringLength(1000)] string? Notes = null);
public sealed record CreateOrderRequest(Guid OperationId, OrderDetailsRequest Details);
public sealed record UpdateOrderRequest(Guid OperationId, [property: Range(1, long.MaxValue)] long ExpectedVersion, OrderDetailsRequest Details);
public sealed record CancelOrderRequest(Guid OperationId, [property: Range(1, long.MaxValue)] long ExpectedVersion,
    [property: Required, StringLength(500, MinimumLength = 3)] string Reason);
public sealed record OrderAddressSnapshot(string Label, AddressDetails AddressDetails, string? Complement, string? Reference);
public sealed record OrderItemResponse(Guid Id, Guid ProductId, string ProductName, string ProductCode, long ProductVersion, string Mode,
    int Quantity, int DeferredContainerQuantity, int CollectNowQuantity, decimal UnitPrice, decimal LineTotal, string Instruction);
public sealed record OrderResponse(Guid Id, long Number, Guid UnitId, Guid CustomerId, string CustomerName, string CustomerPhoneNumber,
    Guid CustomerAddressId, OrderAddressSnapshot Address, string Source, string PaymentTiming, string PaymentMethod,
    bool AllowPayLaterSnapshot, long CreditPolicyVersion, bool AllowContainerReturnLaterSnapshot, long ContainerPolicyVersion,
    string? Notes, string Status, decimal Total, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    DateTimeOffset? CancelledAt, string? CancellationReason, OrderItemResponse[] Items);
public sealed record OrderSummary(Guid Id, long Number, string CustomerName, string CustomerPhoneNumber, string Address,
    string Status, decimal Total, string PaymentTiming, DateTimeOffset CreatedAt, long Version);
public sealed record OrderPage(OrderSummary[] Items, int Total, int Page, int PageSize);
public sealed record OrderEventResponse(Guid Id, string Kind, long Version, string ActorName, DateTimeOffset OccurredAt, OrderResponse Snapshot);
public sealed record OrderEventPage(OrderEventResponse[] Items, int Total, int Page, int PageSize);
public sealed record OrderEventSummaryResponse(Guid Id, string Kind, long Version, string ActorName, DateTimeOffset OccurredAt);
public sealed record OrderEventSummaryPage(OrderEventSummaryResponse[] Items, int Total, int Page, int PageSize);
