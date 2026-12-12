using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using OnEntrega.Application.Maps;

namespace OnEntrega.Infrastructure.Maps;

public sealed class GeoapifyRoutePlanner(HttpClient http, IConfiguration configuration) : IRoutePlanner
{
    public bool Available => !string.IsNullOrWhiteSpace(configuration["Maps:Geoapify:ApiKey"]);

    public Task<PlannedRoute?> CalculateAsync(RouteLocation origin, RouteLocation destination, string mode, CancellationToken ct) =>
        CalculateAsync(new[] { origin, destination }, mode, ct);

    public async Task<PlannedRoute?> CalculateAsync(IReadOnlyList<RouteLocation> waypoints, string mode, CancellationToken ct)
    {
        if (!Available) return null;
        if (waypoints.Count is < 2 or > 51 || waypoints.Any(p => !double.IsFinite(p.Latitude) || !double.IsFinite(p.Longitude)
            || Math.Abs(p.Latitude) > 90 || Math.Abs(p.Longitude) > 180)) throw new ArgumentException("Pontos de rota inválidos.", nameof(waypoints));
        if (mode is not ("motorcycle" or "light_truck" or "drive")) throw new ArgumentException("Perfil de rota inválido.", nameof(mode));
        static string Point(RouteLocation p) => p.Latitude.ToString("R", CultureInfo.InvariantCulture) + "," + p.Longitude.ToString("R", CultureInfo.InvariantCulture);
        var url = "https://api.geoapify.com/v1/routing?waypoints=" + Uri.EscapeDataString(string.Join("|", waypoints.Select(Point)))
            + "&mode=" + mode + "&intermediate_waypoint_mode=stopover&units=metric&format=geojson&traffic=free_flow&apiKey=" + Uri.EscapeDataString(configuration["Maps:Geoapify:ApiKey"]!);
        using var response = await http.GetAsync(url, ct);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var features = json.RootElement.GetProperty("features");
        if (features.GetArrayLength() == 0) return null;
        var feature = features[0]; var geometry = feature.GetProperty("geometry");
        if (geometry.GetProperty("type").GetString() != "MultiLineString") throw new JsonException("Geometria de rota inválida.");
        var coordinates = geometry.GetProperty("coordinates").Deserialize<double[][][]>() ?? throw new JsonException("Rota sem coordenadas.");
        var properties = feature.GetProperty("properties");
        var distance = properties.GetProperty("distance").GetDouble(); var duration = properties.GetProperty("time").GetDouble();
        if (!double.IsFinite(distance) || distance < 0 || !double.IsFinite(duration) || duration < 0
            || coordinates.Length == 0 || coordinates.Sum(line => (long)(line?.Length ?? 0)) > 10000
            || coordinates.Any(line => line is null || line.Length < 2 || line.Any(p => p is null || p.Length != 2
                || !double.IsFinite(p[0]) || !double.IsFinite(p[1]) || Math.Abs(p[0]) > 180 || Math.Abs(p[1]) > 90)))
            throw new JsonException("Dados de rota inválidos.");
        return new(coordinates, distance, duration);
    }
}
