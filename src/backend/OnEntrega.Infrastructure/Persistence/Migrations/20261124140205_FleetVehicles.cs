using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FleetVehicles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "vehicles",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    plate = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: false),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_vehicles", x => x.id);
                    table.UniqueConstraint("AK_vehicles_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_vehicles_plate", "plate ~ '^[A-Z]{3}[0-9][A-Z0-9][0-9]{2}$'");
                    table.CheckConstraint("ck_vehicles_type", "type IN ('motorcycle', 'pickup', 'other')");
                    table.ForeignKey(
                        name: "FK_vehicles_units_tenant_id_unit_id",
                        columns: x => new { x.tenant_id, x.unit_id },
                        principalTable: "units",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_vehicles_tenant_id_plate",
                table: "vehicles",
                columns: new[] { "tenant_id", "plate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_vehicles_tenant_id_unit_id",
                table: "vehicles",
                columns: new[] { "tenant_id", "unit_id" });
            migrationBuilder.Sql("""
                ALTER TABLE vehicles ENABLE ROW LEVEL SECURITY;
                ALTER TABLE vehicles FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_select ON vehicles FOR SELECT USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                CREATE POLICY tenant_insert ON vehicles FOR INSERT WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                CREATE POLICY tenant_update ON vehicles FOR UPDATE USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                CREATE POLICY tenant_delete ON vehicles FOR DELETE USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                -- The schema owner seeds permissions for existing roles inside the migration transaction.
                ALTER TABLE tenant_roles NO FORCE ROW LEVEL SECURITY;
                ALTER TABLE role_permissions NO FORCE ROW LEVEL SECURITY;
                INSERT INTO role_permissions (tenant_id, role_id, permission)
                    SELECT tenant_id, id, 'vehicles.read' FROM tenant_roles WHERE name IN ('Administrador', 'Atendente')
                    ON CONFLICT DO NOTHING;
                INSERT INTO role_permissions (tenant_id, role_id, permission)
                    SELECT tenant_id, id, 'vehicles.manage' FROM tenant_roles WHERE name = 'Administrador'
                    ON CONFLICT DO NOTHING;
                ALTER TABLE tenant_roles FORCE ROW LEVEL SECURITY;
                ALTER TABLE role_permissions FORCE ROW LEVEL SECURITY;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE role_permissions NO FORCE ROW LEVEL SECURITY;
                DELETE FROM role_permissions WHERE permission IN ('vehicles.read', 'vehicles.manage');
                ALTER TABLE role_permissions FORCE ROW LEVEL SECURITY;
                """);
            migrationBuilder.DropTable(
                name: "vehicles");
        }
    }
}
