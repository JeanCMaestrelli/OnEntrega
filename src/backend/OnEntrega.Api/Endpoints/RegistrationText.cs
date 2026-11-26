using OnEntrega.Contracts.V1;

namespace OnEntrega.Api.Endpoints;

internal static class RegistrationText
{
    public static string Upper(string? value) => value?.Trim().ToUpperInvariant() ?? "";
    public static AddressDetails? Upper(AddressDetails? value) => value is null ? null : value with
    {
        Street = Upper(value.Street), Number = Upper(value.Number), Neighborhood = Upper(value.Neighborhood),
        City = Upper(value.City), State = Upper(value.State)
    };
}
