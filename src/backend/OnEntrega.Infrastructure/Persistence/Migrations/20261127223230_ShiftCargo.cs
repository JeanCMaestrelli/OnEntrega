using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ShiftCargo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // New tenant tables are protected even when accessed outside EF query filters.
            migrationBuilder.AddUniqueConstraint(
                name: "AK_unit_stock_movements_tenant_id_unit_id_product_id_id",
                table: "unit_stock_movements",
                columns: new[] { "tenant_id", "unit_id", "product_id", "id" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_operational_shifts_tenant_id_unit_id_id",
                table: "operational_shifts",
                columns: new[] { "tenant_id", "unit_id", "id" });

            migrationBuilder.CreateTable(
                name: "shift_cargo_balances",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shift_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    full_quantity = table.Column<int>(type: "integer", nullable: false),
                    empty_quantity = table.Column<int>(type: "integer", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shift_cargo_balances", x => new { x.tenant_id, x.shift_id, x.product_id });
                    table.CheckConstraint("ck_cargo_balance", "full_quantity >= 0 AND empty_quantity >= 0 AND version > 0");
                    table.ForeignKey(
                        name: "FK_shift_cargo_balances_catalog_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalTable: "catalog_products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_shift_cargo_balances_operational_shifts_tenant_id_unit_id_s~",
                        columns: x => new { x.tenant_id, x.unit_id, x.shift_id },
                        principalTable: "operational_shifts",
                        principalColumns: new[] { "tenant_id", "unit_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "shift_cargo_movements",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    shift_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    full_delta = table.Column<int>(type: "integer", nullable: false),
                    empty_delta = table.Column<int>(type: "integer", nullable: false),
                    full_after = table.Column<int>(type: "integer", nullable: false),
                    empty_after = table.Column<int>(type: "integer", nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    request_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    actor_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stock_movement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shift_cargo_movements", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_cargo_movement", "full_after >= 0 AND empty_after >= 0 AND full_after::bigint - full_delta >= 0 AND empty_after::bigint - empty_delta >= 0 AND ((kind = 'load' AND full_delta >= 0 AND empty_delta >= 0 AND (full_delta > 0 OR empty_delta > 0)) OR (kind = 'return' AND full_delta <= 0 AND empty_delta <= 0 AND (full_delta < 0 OR empty_delta < 0)))");
                    table.CheckConstraint("ck_cargo_stock_reference", "stock_movement_id = id");
                    table.ForeignKey(
                        name: "FK_shift_cargo_movements_catalog_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalTable: "catalog_products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_shift_cargo_movements_operational_shifts_tenant_id_unit_id_~",
                        columns: x => new { x.tenant_id, x.unit_id, x.shift_id },
                        principalTable: "operational_shifts",
                        principalColumns: new[] { "tenant_id", "unit_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_shift_cargo_movements_tenant_memberships_tenant_id_actor_me~",
                        columns: x => new { x.tenant_id, x.actor_membership_id },
                        principalTable: "tenant_memberships",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_shift_cargo_movements_unit_stock_movements_tenant_id_unit_i~",
                        columns: x => new { x.tenant_id, x.unit_id, x.product_id, x.stock_movement_id },
                        principalTable: "unit_stock_movements",
                        principalColumns: new[] { "tenant_id", "unit_id", "product_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_shift_cargo_balances_tenant_id_product_id",
                table: "shift_cargo_balances",
                columns: new[] { "tenant_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "IX_shift_cargo_balances_tenant_id_unit_id_shift_id",
                table: "shift_cargo_balances",
                columns: new[] { "tenant_id", "unit_id", "shift_id" });

            migrationBuilder.CreateIndex(
                name: "IX_shift_cargo_movements_tenant_id_actor_membership_id",
                table: "shift_cargo_movements",
                columns: new[] { "tenant_id", "actor_membership_id" });

            migrationBuilder.CreateIndex(
                name: "IX_shift_cargo_movements_tenant_id_product_id",
                table: "shift_cargo_movements",
                columns: new[] { "tenant_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "IX_shift_cargo_movements_tenant_id_shift_id_occurred_at_id",
                table: "shift_cargo_movements",
                columns: new[] { "tenant_id", "shift_id", "occurred_at", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_shift_cargo_movements_tenant_id_unit_id_product_id_stock_mo~",
                table: "shift_cargo_movements",
                columns: new[] { "tenant_id", "unit_id", "product_id", "stock_movement_id" });

            migrationBuilder.CreateIndex(
                name: "IX_shift_cargo_movements_tenant_id_unit_id_shift_id",
                table: "shift_cargo_movements",
                columns: new[] { "tenant_id", "unit_id", "shift_id" });
            foreach (var table in new[] { "shift_cargo_balances", "shift_cargo_movements" })
            {
                migrationBuilder.Sql($"""
                    ALTER TABLE {table} ENABLE ROW LEVEL SECURITY;
                    ALTER TABLE {table} FORCE ROW LEVEL SECURITY;
                    CREATE POLICY tenant_select ON {table} FOR SELECT USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                    CREATE POLICY tenant_insert ON {table} FOR INSERT WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                    """);
            }
            migrationBuilder.Sql("""
                CREATE POLICY tenant_update ON shift_cargo_balances FOR UPDATE USING
                    (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                CREATE TRIGGER shift_cargo_movement_immutable BEFORE UPDATE OR DELETE ON shift_cargo_movements
                    FOR EACH ROW EXECUTE FUNCTION reject_unit_stock_movement_mutation();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "shift_cargo_balances");

            migrationBuilder.DropTable(
                name: "shift_cargo_movements");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_unit_stock_movements_tenant_id_unit_id_product_id_id",
                table: "unit_stock_movements");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_operational_shifts_tenant_id_unit_id_id",
                table: "operational_shifts");
        }
    }
}
