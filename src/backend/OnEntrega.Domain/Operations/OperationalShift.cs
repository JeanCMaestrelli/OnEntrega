using OnEntrega.Domain.Access;

namespace OnEntrega.Domain.Operations;

public sealed class OperationalShift : ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid Id { get; set; }
    public Guid UnitId { get; set; }
    public Guid VehicleId { get; set; }
    public Guid MembershipId { get; set; }
    public Guid DriverUserId { get; set; }
    public required string DriverName { get; set; }
    public required string VehicleName { get; set; }
    public required string VehiclePlate { get; set; }
    public string Status { get; set; } = "open";
    public DateTimeOffset OpenedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CloseRequestedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public Guid? ClosedByMembershipId { get; set; }
    public string? ClosingNote { get; set; }
    public long Version { get; set; } = 1;
    // Latest sample only: tracking must not grow the operational database indefinitely.
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public double? LocationAccuracy { get; set; }
    public DateTimeOffset? LocationCapturedAt { get; set; }
    public DateTimeOffset? LocationReceivedAt { get; set; }
    public bool LocationIsMocked { get; set; }
}
