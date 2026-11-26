using Npgsql;

namespace OnEntrega.Infrastructure.Persistence;

public static class DatabaseSafety
{
    public static async Task VerifyRuntimeRoleAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT r.rolsuper OR r.rolbypassrls OR EXISTS (
                SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname = 'public' AND c.relname = 'units' AND c.relowner = r.oid
            ) FROM pg_roles r WHERE r.rolname = current_user
            """, connection);
        if (await command.ExecuteScalarAsync() is not false)
            throw new InvalidOperationException("A API exige uma credencial limitada, sem propriedade das tabelas ou desvio de RLS. Use a credencial de migração somente no deploy.");
    }
}
