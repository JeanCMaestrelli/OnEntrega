using Npgsql;

namespace OnEntrega.Infrastructure.Persistence;

public static class DatabaseSafety
{
    public static async Task VerifyRuntimeRoleAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT r.rolsuper OR r.rolbypassrls OR r.rolcreaterole OR r.rolcreatedb
                OR EXISTS (
                    SELECT 1 FROM pg_roles elevated
                    WHERE (elevated.rolsuper OR elevated.rolbypassrls OR elevated.rolcreaterole OR elevated.rolcreatedb)
                        AND pg_has_role(current_user, elevated.oid, 'MEMBER')
                ) OR EXISTS (
                    SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
                    WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p')
                        AND (pg_has_role(current_user, c.relowner, 'MEMBER')
                            OR has_table_privilege(current_user, c.oid, 'TRUNCATE'))
                ) OR EXISTS (
                    SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
                    WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p')
                        AND (c.relname = 'tenants' OR EXISTS (
                            SELECT 1 FROM pg_attribute a WHERE a.attrelid = c.oid
                                AND a.attname = 'tenant_id' AND NOT a.attisdropped
                        )) AND (NOT c.relrowsecurity OR NOT c.relforcerowsecurity)
                )
            FROM pg_roles r WHERE r.rolname = current_user
            """, connection);
        if (await command.ExecuteScalarAsync() is not false)
            throw new InvalidOperationException("A API exige uma credencial limitada, sem privilégios elevados, associação a papéis privilegiados, propriedade das tabelas ou TRUNCATE, e RLS forçado nas tabelas de empresas. Use a credencial de migração somente no deploy.");
    }
}
