using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TenantDiscovery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE POLICY discover_own_tenants ON tenants FOR SELECT USING (
                    EXISTS (SELECT 1 FROM tenant_memberships m
                        WHERE m.tenant_id = tenants.id AND m.is_active
                        AND m.user_id = NULLIF(current_setting('app.user_id', true), '')::uuid)
                );
                CREATE POLICY platform_tenant_directory ON tenants FOR SELECT USING (
                    EXISTS (SELECT 1 FROM auth_users u WHERE u.is_active AND u.is_platform_admin
                        AND u.id = NULLIF(current_setting('app.user_id', true), '')::uuid)
                );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP POLICY platform_tenant_directory ON tenants;
                DROP POLICY discover_own_tenants ON tenants;
                """);
        }
    }
}
