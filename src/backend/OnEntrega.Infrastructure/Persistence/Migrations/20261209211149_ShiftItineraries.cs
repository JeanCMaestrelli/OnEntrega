using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ShiftItineraries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "shift_itinerary_stops",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shift_id = table.Column<Guid>(type: "uuid", nullable: false),
                    dispatch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shift_itinerary_stops", x => new { x.tenant_id, x.shift_id, x.dispatch_id });
                    table.CheckConstraint("ck_itinerary_position", "position >= 0");
                    table.ForeignKey(
                        name: "FK_shift_itinerary_stops_order_dispatches_tenant_id_unit_id_sh~",
                        columns: x => new { x.tenant_id, x.unit_id, x.shift_id, x.dispatch_id },
                        principalTable: "order_dispatches",
                        principalColumns: new[] { "tenant_id", "unit_id", "shift_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_shift_itinerary_stops_tenant_id_unit_id_shift_id_dispatch_id",
                table: "shift_itinerary_stops",
                columns: new[] { "tenant_id", "unit_id", "shift_id", "dispatch_id" });
            migrationBuilder.CreateIndex(
                name: "IX_shift_itinerary_stops_tenant_id_shift_id_position",
                table: "shift_itinerary_stops", columns: new[] { "tenant_id", "shift_id", "position" }, unique: true);
            migrationBuilder.Sql("""
                ALTER TABLE shift_itinerary_stops ENABLE ROW LEVEL SECURITY;
                ALTER TABLE shift_itinerary_stops FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_scope ON shift_itinerary_stops
                    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "shift_itinerary_stops");
        }
    }
}
