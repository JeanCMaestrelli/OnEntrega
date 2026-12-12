using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using OnEntrega.Contracts.V1;

namespace OnEntrega.Api.Realtime;

public interface IOperationMapClient
{
    Task Subscribed();
    Task PositionUpdated(MapPositionUpdate position);
    Task ItineraryChanged(MapItineraryChanged change);
    Task AccessChanged();
}

public sealed class MapSubscriptions
{
    private readonly ConcurrentDictionary<string, MapViewer> viewers = new();
    public void Add(string connectionId, MapViewer viewer) => viewers[connectionId] = viewer;
    public void Remove(string connectionId) => viewers.TryRemove(connectionId, out _);
    public KeyValuePair<string, MapViewer>[] For(Guid tenantId, Guid unitId) => viewers
        .Where(v => v.Value.TenantId == tenantId && v.Value.UnitId == unitId).ToArray();
}

// Subscription scope is immutable for this connection and is derived by server authorization.
// There are no public hub methods allowing a client to join arbitrary companies or publish GPS.
public sealed class OperationMapHub(MapSubscriptions subscriptions) : Hub<IOperationMapClient>
{
    public const string Path = "/api/v1/tenants/{tenantId:guid}/operation-map/live";
    public override async Task OnConnectedAsync()
    {
        if (Context.GetHttpContext()?.Items[typeof(MapViewer)] is not MapViewer viewer) Context.Abort();
        else
        {
            subscriptions.Add(Context.ConnectionId, viewer);
            await Clients.Caller.Subscribed();
        }
        await base.OnConnectedAsync();
    }
    public override Task OnDisconnectedAsync(Exception? exception)
    {
        subscriptions.Remove(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}
