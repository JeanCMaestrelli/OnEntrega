using System.Net.Http.Headers;
using System.Text.Json;
using OnEntrega.Contracts.V1;

namespace OnEntrega.LoadTests;

internal sealed record DriverSeed(Guid ShiftId, string Token);
internal sealed record CompanySeed(Guid TenantId, Guid UnitId, string Token, ProductResponse Product,
    CustomerResponse Customer, DriverSeed[] Drivers);
internal sealed record Manifest(int HostPid, string Database, CompanySeed[] Companies);
internal static class Files
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    public static HttpClient Client(string token)
    {
        var client = new HttpClient(new SocketsHttpHandler { MaxConnectionsPerServer = 16 })
            { BaseAddress = new Uri("https://localhost:7245"), Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
    public static async Task Save(string directory, string name, object data) =>
        await File.WriteAllTextAsync(Path.Combine(directory, name), JsonSerializer.Serialize(data, Json));
}
