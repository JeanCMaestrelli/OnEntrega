using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using OnEntrega.Application.Access;

namespace OnEntrega.Infrastructure.Persistence;

public static class TenantTransaction
{
    public static async Task<IDbContextTransaction> BeginAsync(AppDbContext db, Guid userId, CancellationToken ct)
    {
        var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT set_config('app.user_id', {userId.ToString()}, true)", ct);
            return tx;
        }
        catch { await tx.DisposeAsync(); throw; }
    }

    public static async Task SelectTenantAsync(AppDbContext db, TenantContext context,
        Guid tenantId, Guid userId, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("O contexto exige uma transação ativa.");
        context.SetTenant(tenantId, userId);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT set_config('app.tenant_id', {tenantId.ToString()}, true)", ct);
    }
}
