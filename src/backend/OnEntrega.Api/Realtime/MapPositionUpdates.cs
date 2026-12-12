using Microsoft.AspNetCore.SignalR;
using OnEntrega.Contracts.V1;

namespace OnEntrega.Api.Realtime;

// Scoped to one HTTP/hub position transaction. Only committed positions can leave the API.
public sealed class MapPositionUpdates(MapPositionPublisher publisher, ItineraryChangePublisher itinerary, ILogger<MapPositionUpdates> logger)
{
    private readonly List<MapPositionUpdate> positions = [];
    private readonly HashSet<MapItineraryChanged> changes = [];
    private readonly List<DriverNotice> notices = [];
    public void Add(MapPositionUpdate position) => positions.Add(position);
    public void ItineraryChanged(Guid tenantId, Guid unitId, Guid shiftId) => changes.Add(new(tenantId, unitId, shiftId));
    public void NotifyDriver(DriverNotice notice) => notices.Add(notice);
    public async Task PublishCommittedAsync()
    {
        if (positions.Count == 0 && changes.Count == 0 && notices.Count == 0) return;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            foreach (var position in positions) await publisher.PublishAsync(position, timeout.Token);
            foreach (var notice in notices) await itinerary.PublishNoticeAsync(notice, timeout.Token);
            foreach (var change in changes) await itinerary.PublishAsync(change, timeout.Token);
        }
        catch (Exception error)
        {
            // GPS is already committed. Reconciliation/polling recovers delivery failures.
            logger.LogWarning(error, "Falha na transmissão em tempo real; os dados confirmados permanecem disponíveis pela API.");
        }
    }
}

public sealed class MapPositionPublisher(MapSubscriptions subscriptions, IServiceScopeFactory scopes,
    IHubContext<OperationMapHub, IOperationMapClient> hub)
{
    public async Task PublishAsync(MapPositionUpdate position, CancellationToken ct)
    {
        foreach (var group in subscriptions.For(position.TenantId, position.UnitId).GroupBy(v => v.Value))
        {
            ct.ThrowIfCancellationRequested();
            await using var scope = scopes.CreateAsyncScope();
            var allowed = await scope.ServiceProvider.GetRequiredService<MapRealtimeAccess>().AllowedAsync(group.Key, ct);
            var connections = group.Select(v => v.Key).ToArray();
            if (allowed) await hub.Clients.Clients(connections).PositionUpdated(position).WaitAsync(ct);
            else
            {
                foreach (var connection in connections) subscriptions.Remove(connection);
                await hub.Clients.Clients(connections).AccessChanged().WaitAsync(ct);
            }
        }
    }
}
