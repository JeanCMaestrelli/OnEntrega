using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PlatformMembershipDirectory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE POLICY platform_membership_directory ON tenant_memberships FOR SELECT USING (
                    EXISTS (SELECT 1 FROM auth_users u WHERE u.is_active AND u.is_platform_admin
                        AND u.id = NULLIF(current_setting('app.user_id', true), '')::uuid)
                );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP POLICY platform_membership_directory ON tenant_memberships;");
        }
    }
}
