namespace OnEntrega.Contracts.V1;

public sealed record ReportPositionRequest(double Latitude, double Longitude, double Accuracy,
    DateTimeOffset CapturedAt, bool IsMocked = false);
public sealed record ConfirmDestinationRequest(double Latitude, double Longitude, long ExpectedOrderVersion,
    long ExpectedDestinationVersion, string Provider = "manual");
public sealed record MapPoint(double Latitude, double Longitude);
public sealed record MapRouteRequest(Guid ShiftId);
public sealed record MapRouteResponse(Guid OrderId, Guid ShiftId, MapPoint Origin, MapPoint Destination,
    DateTimeOffset OriginCapturedAt, DateTimeOffset CalculatedAt, string Mode, double[][][] Coordinates,
    double DistanceMeters, double DurationSeconds, ItineraryStopResponse[]? Stops = null, string? ItineraryVersion = null);
public sealed record ItineraryStopResponse(int Position, Guid DispatchId, Guid OrderId, long OrderNumber, int TripNumber,
    string CustomerName, string Address, string Status, MapPoint? Destination, long DestinationVersion,
    OrderCargoPendingResponse[] PendingCargo);
public sealed record ItineraryResponse(Guid ShiftId, string DriverName, string Version, bool CanEdit, ItineraryStopResponse[] Stops);
public sealed record ReorderItineraryRequest(string ExpectedVersion, Guid[] DispatchIds);
public sealed record MapItineraryChanged(Guid TenantId, Guid UnitId, Guid ShiftId);
public sealed record DriverNotice(Guid Id, Guid TenantId, Guid UnitId, Guid ShiftId, Guid RecipientUserId,
    string Kind, Guid? OrderId, long? OrderNumber, Guid? DispatchId, DateTimeOffset CreatedAt);
public sealed record MapPositionUpdate(Guid TenantId, Guid UnitId, Guid ShiftId, MapPoint Position,
    double Accuracy, DateTimeOffset CapturedAt, bool IsMocked);
public sealed record GeocodingCandidate(double Latitude, double Longitude, string Address, string Precision, string PostalCode);
public sealed record MapUnit(Guid Id, string Name, MapPoint? Location = null);
public sealed record MapTrip(Guid ShiftId, int Number, string DriverName, string Status);
public sealed record MapOrder(Guid Id, long Number, string CustomerName, string Address, string Status,
    long Version, long DestinationVersion, MapPoint? Destination, MapTrip[] Trips, long UnassignedQuantity = 0);
public sealed record MapCargo(Guid ProductId, string ProductName, int FullQuantity, int EmptyQuantity, long ReservedFull, long ReservedEmpty, string ProductKind = "container");
public sealed record MapCargoPending(Guid ProductId, string ProductName, long MissingFull, long MissingEmpty, string ProductKind = "container");
public sealed record MapDriver(Guid ShiftId, string Name, string Vehicle, string Status, MapPoint? Position,
    double? Accuracy, DateTimeOffset? CapturedAt, bool IsMocked, string VehicleType = "other", MapCargo[]? Cargo = null,
    MapCargoPending[]? PendingCargo = null, string? VehicleName = null, string? VehiclePlate = null);
public sealed record OperationMapResponse(DateTimeOffset GeneratedAt, Guid? UnitId, MapUnit[] Units,
    MapOrder[] Orders, MapDriver[] Drivers, bool CanReadDrivers, bool GeocodingAvailable, int TotalOrders, int TotalDrivers, bool RoutingAvailable = false);
