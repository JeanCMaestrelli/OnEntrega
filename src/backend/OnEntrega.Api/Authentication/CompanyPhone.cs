using System.Text.RegularExpressions;

namespace OnEntrega.Api.Authentication;

public static class CompanyPhone
{
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Regex.IsMatch(value, @"^[0-9 ()+\-]+$")) return null;
        var digits = Regex.Replace(value, @"[^0-9]", "");
        return Regex.IsMatch(digits, @"^[1-9][0-9]9[0-9]{8}$") ? digits : null;
    }
}
