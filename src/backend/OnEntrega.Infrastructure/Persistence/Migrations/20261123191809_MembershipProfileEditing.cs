using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MembershipProfileEditing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "display_name",
                table: "tenant_memberships",
                type: "character varying(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "version",
                table: "tenant_memberships",
                type: "bigint",
                nullable: false,
                defaultValue: 1L);
            migrationBuilder.Sql("ALTER TABLE tenant_memberships ALTER COLUMN version DROP DEFAULT;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "display_name",
                table: "tenant_memberships");

            migrationBuilder.DropColumn(
                name: "version",
                table: "tenant_memberships");
        }
    }
}
