using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OperationalShifts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_tenant_memberships_tenant_id_id_user_id",
                table: "tenant_memberships",
                columns: new[] { "tenant_id", "id", "user_id" });

            migrationBuilder.CreateTable(
                name: "operational_shifts",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vehicle_id = table.Column<Guid>(type: "uuid", nullable: false),
                    membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    driver_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    driver_name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    vehicle_name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    vehicle_plate = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    close_requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closed_by_membership_id = table.Column<Guid>(type: "uuid", nullable: true),
                    closing_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_operational_shifts", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_shift_state", "status IN ('open','closing','closed') AND version > 0 AND (status <> 'open') = (close_requested_at IS NOT NULL) AND (status = 'closed') = (closed_at IS NOT NULL) AND (status = 'closed') = (closed_by_membership_id IS NOT NULL)");
                    table.CheckConstraint("ck_shift_times", "(close_requested_at IS NULL OR close_requested_at >= opened_at) AND (closed_at IS NULL OR closed_at >= close_requested_at)");
                    table.ForeignKey(
                        name: "FK_operational_shifts_tenant_memberships_tenant_id_closed_by_m~",
                        columns: x => new { x.tenant_id, x.closed_by_membership_id },
                        principalTable: "tenant_memberships",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_operational_shifts_tenant_memberships_tenant_id_membership_~",
                        columns: x => new { x.tenant_id, x.membership_id, x.driver_user_id },
                        principalTable: "tenant_memberships",
                        principalColumns: new[] { "tenant_id", "id", "user_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_operational_shifts_units_tenant_id_unit_id",
                        columns: x => new { x.tenant_id, x.unit_id },
                        principalTable: "units",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_operational_shifts_vehicles_tenant_id_vehicle_id",
                        columns: x => new { x.tenant_id, x.vehicle_id },
                        principalTable: "vehicles",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_operational_shifts_tenant_id_closed_by_membership_id",
                table: "operational_shifts",
                columns: new[] { "tenant_id", "closed_by_membership_id" });

            migrationBuilder.CreateIndex(
                name: "IX_operational_shifts_tenant_id_membership_id_driver_user_id",
                table: "operational_shifts",
                columns: new[] { "tenant_id", "membership_id", "driver_user_id" });

            migrationBuilder.CreateIndex(
                name: "IX_operational_shifts_tenant_id_unit_id_opened_at_id",
                table: "operational_shifts",
                columns: new[] { "tenant_id", "unit_id", "opened_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ux_shift_active_driver",
                table: "operational_shifts",
                column: "driver_user_id",
                unique: true,
                filter: "status <> 'closed'");

            migrationBuilder.CreateIndex(name: "IX_operational_shifts_tenant_id_vehicle_id_opened_at",
                table: "operational_shifts", columns: new[] { "tenant_id", "vehicle_id", "opened_at" });
            migrationBuilder.Sql("""
                ALTER TABLE operational_shifts ENABLE ROW LEVEL SECURITY;
                ALTER TABLE operational_shifts FORCE ROW LEVEL SECURITY;
                CREATE POLICY shift_select ON operational_shifts FOR SELECT USING (
                    tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                    OR (NULLIF(current_setting('app.tenant_id', true), '') IS NULL
                        AND driver_user_id = NULLIF(current_setting('app.user_id', true), '')::uuid));
                CREATE POLICY shift_insert ON operational_shifts FOR INSERT WITH CHECK (
                    tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                    AND driver_user_id = NULLIF(current_setting('app.user_id', true), '')::uuid);
                CREATE POLICY shift_update ON operational_shifts FOR UPDATE USING (
                    tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                -- No delete policy: operational history cannot be removed by the runtime role.
                ALTER TABLE tenant_roles NO FORCE ROW LEVEL SECURITY;
                ALTER TABLE role_permissions NO FORCE ROW LEVEL SECURITY;
                INSERT INTO role_permissions (tenant_id, role_id, permission)
                    SELECT tenant_id, id, 'shifts.read' FROM tenant_roles WHERE name IN ('Administrador','Atendente') ON CONFLICT DO NOTHING;
                INSERT INTO role_permissions (tenant_id, role_id, permission)
                    SELECT tenant_id, id, 'shifts.manage' FROM tenant_roles WHERE name = 'Administrador' ON CONFLICT DO NOTHING;
                INSERT INTO role_permissions (tenant_id, role_id, permission)
                    SELECT tenant_id, id, 'shifts.operate' FROM tenant_roles WHERE name IN ('Administrador','Entregador') ON CONFLICT DO NOTHING;
                ALTER TABLE tenant_roles FORCE ROW LEVEL SECURITY;
                ALTER TABLE role_permissions FORCE ROW LEVEL SECURITY;
                """);

            migrationBuilder.CreateIndex(
                name: "ux_shift_active_vehicle",
                table: "operational_shifts",
                columns: new[] { "tenant_id", "vehicle_id" },
                unique: true,
                filter: "status <> 'closed'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE role_permissions NO FORCE ROW LEVEL SECURITY;
                DELETE FROM role_permissions WHERE permission IN ('shifts.read','shifts.manage','shifts.operate');
                ALTER TABLE role_permissions FORCE ROW LEVEL SECURITY;
                """);
            migrationBuilder.DropTable(
                name: "operational_shifts");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_tenant_memberships_tenant_id_id_user_id",
                table: "tenant_memberships");
        }
    }
}
