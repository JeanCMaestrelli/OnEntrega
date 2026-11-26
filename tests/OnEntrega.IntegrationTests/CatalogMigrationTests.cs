using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using OnEntrega.Application.Access;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.IntegrationTests;

public sealed class CatalogMigrationTests
{
    [Fact]
    public async Task Migration_preserves_catalog_ids_prices_and_original_rows_and_imports_unpriced_items_inactive()
    {
        var admin = Environment.GetEnvironmentVariable("ONENTREGA_TEST_ADMIN_CS")!;
        var database = "onentrega_catalog_migration_" + Guid.NewGuid().ToString("N");
        await using var connection = new NpgsqlConnection(admin); await connection.OpenAsync();
        await new NpgsqlCommand($"CREATE DATABASE {database}", connection).ExecuteNonQueryAsync();
        var target = new NpgsqlConnectionStringBuilder(admin) { Database = database, Pooling = false }.ConnectionString;
        try
        {
            await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(target).Options, new TenantContext());
            await db.GetService<IMigrator>().MigrateAsync("20261124144532_ProductCatalog");
            var tenant = Guid.NewGuid(); var full = Guid.NewGuid(); var empty = Guid.NewGuid(); var unpriced = Guid.NewGuid(); var product = Guid.NewGuid();
            await using (var seed = new NpgsqlConnection(target))
            {
                await seed.OpenAsync(); await using var tx = await seed.BeginTransactionAsync();
                var command = new NpgsqlCommand("""
                    ALTER TABLE tenants NO FORCE ROW LEVEL SECURITY;
                    ALTER TABLE stock_items NO FORCE ROW LEVEL SECURITY;
                    ALTER TABLE products NO FORCE ROW LEVEL SECURITY;
                    INSERT INTO tenants (id,name,time_zone,is_active,version,created_at) VALUES (@tenant,'MIGRATION','America/Sao_Paulo',true,1,now());
                    INSERT INTO stock_items (id,tenant_id,code,name,kind,unit_code,is_active,version) VALUES
                        (@full,@tenant,'AGUA20','ÁGUA 20 L','full','UN',true,1),
                        (@empty,@tenant,'AGUA20-VAZIO','GALÃO VAZIO','empty','UN',true,1),
                        (@unpriced,@tenant,'GAS13','GÁS 13 KG','full','UN',true,1);
                    INSERT INTO products (id,tenant_id,code,name,stock_item_id,empty_stock_item_id,base_price,is_active,version)
                        VALUES (@product,@tenant,'AGUA-TROCA','ÁGUA TROCA',@full,@empty,12.35,true,4);
                    ALTER TABLE tenants FORCE ROW LEVEL SECURITY;
                    ALTER TABLE stock_items FORCE ROW LEVEL SECURITY;
                    ALTER TABLE products FORCE ROW LEVEL SECURITY;
                    """, seed);
                command.Parameters.AddWithValue("tenant", tenant); command.Parameters.AddWithValue("full", full); command.Parameters.AddWithValue("empty", empty);
                command.Parameters.AddWithValue("unpriced", unpriced); command.Parameters.AddWithValue("product", product);
                await command.ExecuteNonQueryAsync(); await tx.CommitAsync();
            }
            await db.Database.MigrateAsync();
            await using var check = new NpgsqlConnection(target); await check.OpenAsync();
            await using var readTx = await check.BeginTransactionAsync();
            var scope = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenant, true)", check); scope.Parameters.AddWithValue("tenant", tenant.ToString()); await scope.ExecuteNonQueryAsync();
            var read = new NpgsqlCommand("SELECT id,exchange_price,full_container_price,empty_container_price,is_active,version FROM catalog_products ORDER BY code", check);
            await using (var reader = await read.ExecuteReaderAsync())
            {
                Assert.True(await reader.ReadAsync()); Assert.Equal(product, reader.GetGuid(0)); Assert.Equal(12.35m, reader.GetDecimal(1));
                Assert.True(reader.IsDBNull(2)); Assert.True(reader.IsDBNull(3)); Assert.True(reader.GetBoolean(4)); Assert.Equal(4, reader.GetInt64(5));
                Assert.True(await reader.ReadAsync()); Assert.Equal(unpriced, reader.GetGuid(0)); Assert.True(reader.IsDBNull(1)); Assert.False(reader.GetBoolean(4));
                Assert.False(await reader.ReadAsync());
            }
            Assert.Equal(3L, await new NpgsqlCommand("SELECT count(*) FROM legacy_stock_items", check).ExecuteScalarAsync());
            Assert.Equal(1L, await new NpgsqlCommand("SELECT count(*) FROM legacy_products", check).ExecuteScalarAsync());
            Assert.Equal(3L, await new NpgsqlCommand("SELECT count(*) FROM pg_class WHERE relname IN ('catalog_products','legacy_products','legacy_stock_items') AND relrowsecurity AND relforcerowsecurity", check).ExecuteScalarAsync());
            await readTx.CommitAsync();
        }
        finally { await new NpgsqlCommand($"DROP DATABASE {database} WITH (FORCE)", connection).ExecuteNonQueryAsync(); }
    }
}
