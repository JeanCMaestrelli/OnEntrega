namespace OnEntrega.Contracts.V1;

public sealed record OverviewUnitResponse(Guid Id, string Name, bool IsActive);
public sealed record OverviewOrderCounts(int Pending, int Assigned, int InDelivery, int DeliveredToday, int CancelledToday);
public sealed record OverviewOrderResponse(Guid Id, long Number, string CustomerName, string Status,
    DateTimeOffset CreatedAt, OrderDeliveryProgressResponse DeliveryProgress);
public sealed record OverviewShiftResponse(Guid Id, string DriverName, string VehicleName, string VehiclePlate,
    string Status, DateTimeOffset OpenedAt);
public sealed record OverviewShiftsResponse(int Open, int Closing, int ActiveDrivers, OverviewShiftResponse[] Items);
public sealed record OverviewPaymentResponse(decimal Amount, int Orders);
public sealed record OverviewContainersResponse(long Quantity, int Orders);
public sealed record OverviewResponse(DateTimeOffset GeneratedAt, DateOnly BusinessDate, string TimeZone,
    Guid? UnitId, OverviewUnitResponse[] Units, OverviewOrderCounts? Orders, OverviewOrderResponse[] ActiveOrders,
    OverviewShiftsResponse? Shifts, OverviewPaymentResponse? Payments, OverviewContainersResponse? Containers);
