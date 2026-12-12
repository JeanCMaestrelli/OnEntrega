namespace OnEntrega.Contracts.V1;

public sealed record OpenShiftRequest(Guid OperationId, Guid UnitId, Guid VehicleId);
public sealed record RequestShiftCloseRequest(long ExpectedVersion);
public sealed record ConfirmShiftCloseRequest(long ExpectedVersion, bool ReconciliationConfirmed, string? Note);
public sealed record ActiveShiftReference(Guid Id, Guid TenantId, Guid UnitId);
public sealed record ShiftVehicleResponse(Guid Id, string Name, string Plate, string Type = "other");
public sealed record ShiftResponse(Guid Id, Guid UnitId, string UnitName, Guid VehicleId,
    string VehicleName, string VehiclePlate, string DriverName, string Status,
    DateTimeOffset OpenedAt, DateTimeOffset? CloseRequestedAt, DateTimeOffset? ClosedAt,
    string? ClosingNote, long Version, string VehicleType = "other", MapPoint? UnitLocation = null);
