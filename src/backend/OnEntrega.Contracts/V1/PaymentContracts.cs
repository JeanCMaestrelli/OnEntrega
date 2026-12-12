using System.ComponentModel.DataAnnotations;

namespace OnEntrega.Contracts.V1;

public sealed record OrderObligationsResponse(decimal DeliveredAmount, decimal ReceivedAmount, decimal PendingPayment,
    long PendingContainers, int ReceiptCount);
public sealed record OrderObligationsSummary(int PaymentOrders, decimal PendingPayment, int ContainerOrders, long PendingContainers);
public sealed record CustomerPaymentOrderResponse(Guid Id, long Number, string Status, DateTimeOffset CreatedAt, decimal Total,
    decimal DeliveredAmount, decimal ReceivedAmount, decimal PendingPayment);
public sealed record CustomerPaymentPage(CustomerPaymentOrderResponse[] Items, int Total, int Page, int PageSize,
    decimal PendingPayment, int PendingOrders);
public sealed record PaymentReceiptResponse(Guid Id, Guid OrderId, long OrderNumber, decimal Amount, string Method,
    string Notes, string ActorName, DateTimeOffset ReceivedAt);
public sealed record PaymentReceiptPage(PaymentReceiptResponse[] Items, int Total, int Page, int PageSize);
public sealed record ReceiveOrderPaymentRequest(Guid OperationId, decimal Amount, decimal ExpectedPendingPayment,
    [property: Required, RegularExpression("^(cash|card|pix)$")] string Method,
    [property: Required, StringLength(500, MinimumLength = 3)] string Notes);
