using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Realtime;

public sealed class DriverLocationSubscriptions
{
    private readonly ConcurrentDictionary<string, LocationSender> senders = new();
    public void Add(string connection, LocationSender sender) => senders[connection] = sender;
    public void Remove(string connection) => senders.TryRemove(connection, out _);
    public KeyValuePair<string, LocationSender>[] For(Guid tenant, Guid shift) => senders
        .Where(s => s.Value.TenantId == tenant && s.Value.ShiftId == shift).ToArray();
}

// A small invalidation event only after commit. Both audiences are reauthorized before notification.
public sealed class ItineraryChangePublisher(MapSubscriptions viewers, DriverLocationSubscriptions senders,
    IServiceScopeFactory scopes, IHubContext<OperationMapHub, IOperationMapClient> central, IHubContext<DriverLocationHub> apps)
{
    public async Task PublishNoticeAsync(DriverNotice notice, CancellationToken ct)
    {
        foreach (var group in senders.For(notice.TenantId, notice.ShiftId)
            .Where(s => s.Value.UserId == notice.RecipientUserId).GroupBy(s => s.Value))
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            bool allowed;
            await using (var tx = await TenantTransaction.BeginAsync(db, group.Key.UserId, ct))
                allowed = await scope.ServiceProvider.GetRequiredService<DriverLocationAccess>().PrepareAsync(group.Key, ct)
                    && await db.OperationalShifts.AnyAsync(s => s.Id == notice.ShiftId && s.UnitId == notice.UnitId
                        && s.DriverUserId == notice.RecipientUserId && s.Status != "closed"
                        && db.Units.Any(u => u.Id == s.UnitId && u.IsActive)
                        && db.Vehicles.Any(v => v.Id == s.VehicleId && v.UnitId == s.UnitId && v.IsActive), ct);
            if (allowed) await apps.Clients.Clients(group.Select(s => s.Key).ToArray()).SendAsync("DriverNotice", notice, ct);
        }
    }
    public async Task PublishAsync(MapItineraryChanged change, CancellationToken ct)
    {
        foreach (var group in viewers.For(change.TenantId, change.UnitId).GroupBy(v => v.Value))
        {
            await using var scope = scopes.CreateAsyncScope();
            if (await scope.ServiceProvider.GetRequiredService<MapRealtimeAccess>().AllowedAsync(group.Key, ct))
                await central.Clients.Clients(group.Select(v => v.Key).ToArray()).ItineraryChanged(change).WaitAsync(ct);
        }
        foreach (var group in senders.For(change.TenantId, change.ShiftId).GroupBy(s => s.Value))
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            bool allowed;
            await using (var tx = await TenantTransaction.BeginAsync(db, group.Key.UserId, ct))
                allowed = await scope.ServiceProvider.GetRequiredService<DriverLocationAccess>().PrepareAsync(group.Key, ct);
            if (allowed) await apps.Clients.Clients(group.Select(s => s.Key).ToArray()).SendAsync("ItineraryChanged", change, ct);
        }
    }
}
