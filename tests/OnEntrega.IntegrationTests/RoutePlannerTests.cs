using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using OnEntrega.Infrastructure.Maps;
using OnEntrega.Application.Maps;

namespace OnEntrega.IntegrationTests;

public sealed class RoutePlannerTests
{
    private const string Valid = """{"features":[{"geometry":{"type":"MultiLineString","coordinates":[[[-49.3,-25.4],[-49.31,-25.41]]]},"properties":{"distance":1520.5,"time":230.2}}]}""";
    [Fact]
    public async Task Multiple_stops_preserve_the_chosen_order_in_one_provider_request()
    {
        var handler = new Handler(Valid); using var http = new HttpClient(handler);
        var planner = Planner(http);
        await planner.CalculateAsync(new[] { new RouteLocation(-25.4, -49.3), new(-25.42, -49.32), new(-25.41, -49.31) }, "motorcycle", default);
        var query = QueryHelpers.ParseQuery(handler.Uri!.Query);
        Assert.Equal("-25.4,-49.3|-25.42,-49.32|-25.41,-49.31", query["waypoints"]);
        Assert.Equal("stopover", query["intermediate_waypoint_mode"]);
        Assert.False(query.ContainsKey("optimize_stops"));
    }
    [Theory]
    [InlineData("motorcycle")]
    [InlineData("light_truck")]
    [InlineData("drive")]
    public async Task Routing_sends_latitude_first_and_returns_sanitized_longitude_first_geometry(string mode)
    {
        var handler = new Handler(Valid); using var http = new HttpClient(handler);
        var planner = Planner(http);
        var route = await planner.CalculateAsync(new(-25.4, -49.3), new(-25.41, -49.31), mode, default);
        var query = QueryHelpers.ParseQuery(handler.Uri!.Query);
        Assert.Equal("https", handler.Uri.Scheme); Assert.Equal("api.geoapify.com", handler.Uri.Host); Assert.Equal("/v1/routing", handler.Uri.AbsolutePath);
        Assert.Equal("-25.4,-49.3|-25.41,-49.31", query["waypoints"]);
        Assert.Equal(mode, query["mode"]); Assert.Equal("metric", query["units"]); Assert.Equal("free_flow", query["traffic"]);
        Assert.Equal(1520.5, route!.DistanceMeters); Assert.Equal(230.2, route.DurationSeconds);
        Assert.Equal(new double[] { -49.3, -25.4 }, route.Coordinates[0][0]);
    }
    [Theory]
    [InlineData("{\"features\":[]}")]
    public async Task No_route_is_distinct_from_a_provider_failure(string json)
    {
        using var http = new HttpClient(new Handler(json));
        Assert.Null(await Planner(http).CalculateAsync(new(0, 0), new(1, 1), "drive", default));
    }
    [Theory]
    [InlineData("[[[181,0],[0,0]]]")]
    [InlineData("[[[0,91],[0,0]]]")]
    [InlineData("[[[0,0]]]")]
    [InlineData("[[[0,0,0],[0,0]]]")]
    [InlineData("[]")]
    [InlineData("[null]")]
    public async Task Invalid_geometry_is_rejected(string coordinates)
    {
        var json = "{\"features\":[{\"geometry\":{\"type\":\"MultiLineString\",\"coordinates\":" + coordinates + "},\"properties\":{\"distance\":1,\"time\":2}}]}";
        using var http = new HttpClient(new Handler(json));
        await Assert.ThrowsAsync<JsonException>(() => Planner(http).CalculateAsync(new(0, 0), new(1, 1), "drive", default));
    }
    [Fact]
    public async Task Provider_failure_and_cancellation_are_not_reported_as_an_empty_route()
    {
        using var http = new HttpClient(new Handler(Valid, HttpStatusCode.TooManyRequests));
        await Assert.ThrowsAsync<HttpRequestException>(() => Planner(http).CalculateAsync(new(0, 0), new(1, 1), "drive", default));
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Planner(http).CalculateAsync(new(0, 0), new(1, 1), "drive", cancelled.Token));
    }
    private static GeoapifyRoutePlanner Planner(HttpClient http) => new(http, new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Maps:Geoapify:ApiKey"] = "test-only-key" }).Build());
    private sealed class Handler(string json, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public Uri? Uri;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested(); Uri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(json) });
        }
    }
}
