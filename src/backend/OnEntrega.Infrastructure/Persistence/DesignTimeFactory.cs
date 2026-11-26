using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using OnEntrega.Application.Access;

namespace OnEntrega.Infrastructure.Persistence;

public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Database")
            ?? (System.Environment.GetEnvironmentVariable("DB_CONNECTION") ?? throw new System.InvalidOperationException("Configure DB_CONNECTION."));
        return new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options,
            new TenantContext());
    }
}
