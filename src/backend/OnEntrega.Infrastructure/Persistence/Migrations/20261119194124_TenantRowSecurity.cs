using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations;

public partial class TenantRowSecurity : Migration
{
    private static readonly string[] Tables =
        ["tenants", "units", "tenant_memberships", "membership_units", "tenant_roles", "role_permissions", "membership_roles", "audit_events"];

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        foreach (var table in Tables)
        {
            var key = table == "tenants" ? "id" : "tenant_id";
            var tenant = $"{key} = NULLIF(current_setting('app.tenant_id', true), '')::uuid";
            migrationBuilder.Sql($"""
                ALTER TABLE {table} ENABLE ROW LEVEL SECURITY;
                ALTER TABLE {table} FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_select ON {table} FOR SELECT USING ({tenant});
                CREATE POLICY tenant_insert ON {table} FOR INSERT WITH CHECK ({tenant});
                CREATE POLICY tenant_update ON {table} FOR UPDATE USING ({tenant}) WITH CHECK ({tenant});
                CREATE POLICY tenant_delete ON {table} FOR DELETE USING ({tenant});
                """);
        }
        migrationBuilder.Sql("""
            CREATE POLICY own_memberships ON tenant_memberships FOR SELECT
            USING (user_id = NULLIF(current_setting('app.user_id', true), '')::uuid);
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP POLICY own_memberships ON tenant_memberships;");
        foreach (var table in Tables)
        {
            migrationBuilder.Sql($"""
                DROP POLICY tenant_select ON {table};
                DROP POLICY tenant_insert ON {table};
                DROP POLICY tenant_update ON {table};
                DROP POLICY tenant_delete ON {table};
                ALTER TABLE {table} NO FORCE ROW LEVEL SECURITY;
                ALTER TABLE {table} DISABLE ROW LEVEL SECURITY;
                """);
        }
    }
}
