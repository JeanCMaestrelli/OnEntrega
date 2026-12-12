using Microsoft.EntityFrameworkCore;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Realtime;

// HTTP contingency and the live channel use the same validation and atomic write.
public static class PositionReports
{
    public static async Task<(int Status, bool Accepted)> WriteAsync(Guid shiftId, ReportPositionRequest request,
        AppDbContext db, TenantContext ctx, MapPositionUpdates updates, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        if (!double.IsFinite(request.Latitude) || !double.IsFinite(request.Longitude)
            || Math.Abs(request.Latitude) > 90 || Math.Abs(request.Longitude) > 180
            || !double.IsFinite(request.Accuracy) || request.Accuracy < 0 || request.Accuracy > 1000
            || request.CapturedAt < now.AddMinutes(-2) || request.CapturedAt > now.AddSeconds(15)) return (400, false);
        var shift = db.OperationalShifts.Where(s => s.Id == shiftId && s.DriverUserId == ctx.UserId
            && s.MembershipId == ctx.MembershipId && s.Status != "closed" && (ctx.AllUnits || ctx.UnitIds.Contains(s.UnitId)));
        var unitId = await shift.Where(s => s.OpenedAt <= request.CapturedAt).Select(s => (Guid?)s.UnitId).SingleOrDefaultAsync(ct);
        if (unitId is null) return (404, false);
        // A delayed or duplicated fallback cannot overwrite a newer fix or alter the business version.
        var changed = await shift.Where(s => s.OpenedAt <= request.CapturedAt && (s.LocationCapturedAt == null || s.LocationCapturedAt < request.CapturedAt))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Latitude, request.Latitude).SetProperty(x => x.Longitude, request.Longitude)
                .SetProperty(x => x.LocationAccuracy, request.Accuracy).SetProperty(x => x.LocationCapturedAt, request.CapturedAt.ToUniversalTime())
                .SetProperty(x => x.LocationReceivedAt, now).SetProperty(x => x.LocationIsMocked, request.IsMocked), ct);
        if (changed == 1) updates.Add(new(ctx.TenantId!.Value, unitId.Value, shiftId,
            new(request.Latitude, request.Longitude), request.Accuracy, request.CapturedAt.ToUniversalTime(), request.IsMocked));
        return (200, changed == 1);
    }
}
