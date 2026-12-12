namespace OnEntrega.Application.Maps;

public sealed record RouteLocation(double Latitude, double Longitude);
// GeoJSON uses longitude first. Keep only the geometry and totals needed by the map.
public sealed record PlannedRoute(double[][][] Coordinates, double DistanceMeters, double DurationSeconds);
public interface IRoutePlanner
{
    bool Available { get; }
    Task<PlannedRoute?> CalculateAsync(RouteLocation origin, RouteLocation destination, string mode, CancellationToken ct);
    async Task<PlannedRoute?> CalculateAsync(IReadOnlyList<RouteLocation> waypoints, string mode, CancellationToken ct)
    {
        if (waypoints.Count is < 2 or > 51) throw new ArgumentException("Informe de 2 a 51 pontos.", nameof(waypoints));
        var lines = new List<double[][]>(); double distance = 0, duration = 0;
        for (var i = 1; i < waypoints.Count; i++)
        {
            var leg = await CalculateAsync(waypoints[i - 1], waypoints[i], mode, ct);
            if (leg is null) return null;
            lines.AddRange(leg.Coordinates); distance += leg.DistanceMeters; duration += leg.DurationSeconds;
        }
        return new(lines.ToArray(), distance, duration);
    }
}
