using System.ComponentModel.DataAnnotations;

namespace OnEntrega.Contracts.V1;

public sealed record CreateVehicleRequest(
    [property: Required, StringLength(160, MinimumLength = 2)] string Name,
    [property: Required, StringLength(10)] string Plate,
    [property: Required, RegularExpression("^(motorcycle|pickup|other)$")] string Type,
    Guid UnitId);

public sealed record UpdateVehicleRequest(
    [property: Required, StringLength(160, MinimumLength = 2)] string Name,
    [property: Required, StringLength(10)] string Plate,
    [property: Required, RegularExpression("^(motorcycle|pickup|other)$")] string Type,
    Guid UnitId, bool IsActive, [property: Range(1, long.MaxValue)] long ExpectedVersion);

public sealed record VehicleResponse(Guid Id, string Name, string Plate, string Type, Guid UnitId,
    string UnitName, bool IsActive, long Version);
