using System.Text.Json;
using Microsoft.Extensions.Configuration;
using OnEntrega.Application.Maps;

namespace OnEntrega.Infrastructure.Maps;

public sealed class GeoapifyGeocoder(HttpClient http, IConfiguration configuration) : IAddressGeocoder
{
    public bool Available => !string.IsNullOrWhiteSpace(configuration["Maps:Geoapify:ApiKey"]);
    public async Task<AddressCandidate[]> SearchAsync(GeocodingAddress address, CancellationToken ct)
    {
        if (!Available) return [];
        // Fixed host, no redirects, no request logging (the provider authenticates in the query).
        var path = "https://api.geoapify.com/v1/geocode/search?format=json&limit=5&lang=pt&filter=countrycode:br&country=Brasil"
            + "&postcode=" + Uri.EscapeDataString(address.PostalCode) + "&street=" + Uri.EscapeDataString(address.Street)
            + "&housenumber=" + Uri.EscapeDataString(address.Number) + "&city=" + Uri.EscapeDataString(address.City)
            + "&state=" + Uri.EscapeDataString(address.State) + "&apiKey=" + Uri.EscapeDataString(configuration["Maps:Geoapify:ApiKey"]!);
        using var response = await http.GetAsync(path, ct);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return json.RootElement.GetProperty("results").EnumerateArray().Take(5).Select(x => new AddressCandidate(
            x.GetProperty("lat").GetDouble(), x.GetProperty("lon").GetDouble(),
            x.GetProperty("formatted").GetString() ?? $"{address.Street}, {address.Number} — {address.City}/{address.State}",
            x.TryGetProperty("result_type", out var type) ? type.GetString() ?? "unknown" : "unknown",
            x.TryGetProperty("postcode", out var postcode) && postcode.ValueKind == JsonValueKind.String ? postcode.GetString() : null))
            .Where(x => double.IsFinite(x.Latitude) && double.IsFinite(x.Longitude)
                && Math.Abs(x.Latitude) <= 90 && Math.Abs(x.Longitude) <= 180).ToArray();
    }
}
