using System.ComponentModel.DataAnnotations;

namespace OnEntrega.Contracts.V1;

public sealed record OrderItemRequest(Guid ProductId,
    [property: Required, RegularExpression("^(exchange|full_container|empty_container|unit)$")] string Mode,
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
    DateTimeOffset? CancelledAt, string? CancellationReason, OrderItemResponse[] Items, OrderAssignmentResponse? Assignment = null,
    OrderDispatchResponse[]? Dispatches = null, OrderUnassignedItemResponse[]? UnassignedItems = null,
    Guid? DispatchId = null, int? DispatchNumber = null, decimal DeliveredAmount = 0, decimal PaidAmount = 0,
    OrderDeliveryProgressResponse? DeliveryProgress = null, OrderObligationsResponse? Obligations = null,
    ContainerReturnBalanceResponse[]? ContainerReturnBalances = null, OrderDestinationResponse? Destination = null);
public sealed record OrderDestinationResponse(double Latitude, double Longitude, string Provider, DateTimeOffset ConfirmedAt, long Version);
public sealed record OrderSummary(Guid Id, long Number, string CustomerName, string CustomerPhoneNumber, string Address,
    string Status, decimal Total, string PaymentTiming, DateTimeOffset CreatedAt, long Version, OrderAssignmentResponse? Assignment = null,
    OrderDispatchSummaryResponse[]? Dispatches = null, long UnassignedQuantity = 0, OrderDeliveryProgressResponse? DeliveryProgress = null,
    Guid CustomerId = default, OrderObligationsResponse? Obligations = null);
public sealed record OrderDeliveryPendingItemResponse(Guid OrderItemId, Guid ProductId, string ProductName, string Mode, int Quantity);
public sealed record OrderDeliveryProgressResponse(long OrderedQuantity, long DeliveredQuantity, OrderDeliveryPendingItemResponse[] PendingItems)
{
    public long PendingQuantity => OrderedQuantity - DeliveredQuantity;
}
public sealed record OrderPage(OrderSummary[] Items, int Total, int Page, int PageSize, OrderObligationsSummary? ObligationsSummary = null);
public sealed record OrderEventResponse(Guid Id, string Kind, long Version, string ActorName, DateTimeOffset OccurredAt, OrderResponse Snapshot, string? Reason = null);
public sealed record OrderEventPage(OrderEventResponse[] Items, int Total, int Page, int PageSize);
public sealed record OrderEventSummaryResponse(Guid Id, string Kind, long Version, string ActorName, DateTimeOffset OccurredAt, string? Reason = null);
public sealed record OrderEventSummaryPage(OrderEventSummaryResponse[] Items, int Total, int Page, int PageSize);
public sealed record OrderCargoPendingResponse(Guid ProductId, string ProductName, long MissingFull, long MissingEmpty,
    long? InPossessionFull = null, long? InPossessionEmpty = null, string ProductKind = "container");
public sealed record OrderAssignmentResponse(Guid ShiftId, string DriverName, string VehicleName, string VehiclePlate, DateTimeOffset AssignedAt,
    OrderCargoPendingResponse[]? PendingCargo = null);
public sealed record AssignOrderItemRequest(Guid OrderItemId, int Quantity);
public sealed record AssignOrderRequest(Guid OperationId, Guid ShiftId, long ExpectedVersion, AssignOrderItemRequest[]? Items = null);
public sealed record UnassignOrderRequest(Guid OperationId, long ExpectedVersion, string Reason, Guid? DispatchId = null);
public sealed record OrderDispatchResponse(Guid Id, int Number, OrderAssignmentResponse Assignment, OrderItemResponse[] Items,
    string Status = "assigned", long Version = 1, DateTimeOffset? StartedAt = null, DateTimeOffset? DeliveredAt = null,
    decimal DeliveredAmount = 0, decimal PaidAmount = 0, string? PaymentMethod = null, DeliveryItemRequest[]? Outcome = null,
    PriorContainerReturnResponse[]? ContainerReturns = null);
public sealed record OrderDispatchSummaryResponse(Guid Id, int Number, OrderAssignmentResponse Assignment, string Status = "assigned");
public sealed record OrderUnassignedItemResponse(Guid OrderItemId, Guid ProductId, string ProductName, string Mode, int Quantity);
public sealed record AssignmentCargoResponse(Guid ProductId, string ProductName, long RequiredFull, long RequiredEmpty, long AvailableFull, long AvailableEmpty, string ProductKind = "container");
public sealed record AssignmentLocationResponse(double Latitude, double Longitude, double? Accuracy, DateTimeOffset CapturedAt, bool IsMocked);
public sealed record AssignmentOptionResponse(Guid ShiftId, string DriverName, string VehicleName, string VehiclePlate, bool CanFulfill,
    AssignmentCargoResponse[] Cargo, AssignmentLocationResponse? Location = null, int ActiveTrips = 0,
    string VehicleType = "other", bool CanReadLocation = false);
public sealed record AssignedOrderPage(OrderResponse[] Items, int Total, int Page, int PageSize);
public sealed record StartDeliveryRequest(Guid OperationId, long ExpectedVersion, DateTimeOffset OccurredAt);
public sealed record DeliveryItemRequest(Guid OrderItemId, int DeliveredQuantity, int CollectedQuantity);
public sealed record CompleteDeliveryRequest(Guid OperationId, long ExpectedVersion, DateTimeOffset OccurredAt,
    DeliveryItemRequest[] Items, decimal PaidAmount, string PaymentMethod, PriorContainerReturnRequest[]? ContainerReturns = null);
public sealed record PriorContainerReturnRequest(Guid ProductId, int Quantity);
public sealed record ContainerReturnBalanceResponse(Guid ProductId, long PendingQuantity);
public sealed record PriorContainerReturnResponse(Guid ProductId, string ProductName, long Quantity);
public sealed record DeliveryReceiptResponse(Guid DispatchId, string Status, long Version, DateTimeOffset? StartedAt,
    DateTimeOffset? DeliveredAt, decimal DeliveredAmount, decimal PaidAmount, OrderDispatchResponse? NextTrip = null,
    OrderDeliveryProgressResponse? DeliveryProgress = null, PriorContainerReturnResponse[]? ContainerReturns = null);
