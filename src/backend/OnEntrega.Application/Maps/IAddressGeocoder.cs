namespace OnEntrega.Application.Maps;

public sealed record GeocodingAddress(string PostalCode, string Street, string Number, string City, string State);
public sealed record AddressCandidate(double Latitude, double Longitude, string Address, string Precision, string? PostalCode = null);
public interface IAddressGeocoder
{
    bool Available { get; }
    Task<AddressCandidate[]> SearchAsync(GeocodingAddress address, CancellationToken ct);
}

public static class GeocodingMatches
{
    // Match provider metadata, never a CEP embedded in the formatted display text.
    public static AddressCandidate[] ForPostalCode(IEnumerable<AddressCandidate> candidates, string postalCode) => candidates
        .Where(x => Normalize(x.PostalCode) is { } code && code == Normalize(postalCode))
        .DistinctBy(x => (x.Latitude, x.Longitude, x.Precision)).ToArray();

    private static string? Normalize(string? value) => value is not null && System.Text.RegularExpressions.Regex.IsMatch(value.Trim(), @"^[0-9]{5}-?[0-9]{3}$")
        ? value.Trim().Replace("-", "") : null;
}
