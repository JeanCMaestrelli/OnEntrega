using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UnitStock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "unit_stock_balances",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    full_quantity = table.Column<int>(type: "integer", nullable: false),
                    empty_quantity = table.Column<int>(type: "integer", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_unit_stock_balances", x => new { x.tenant_id, x.unit_id, x.product_id });
                    table.CheckConstraint("ck_unit_stock_nonnegative", "full_quantity >= 0 AND empty_quantity >= 0 AND version > 0");
                    table.ForeignKey(
                        name: "FK_unit_stock_balances_catalog_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalTable: "catalog_products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_unit_stock_balances_units_tenant_id_unit_id",
                        columns: x => new { x.tenant_id, x.unit_id },
                        principalTable: "units",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "unit_stock_movements",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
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
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_unit_stock_movements", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_unit_stock_movement_after", "full_after >= 0 AND empty_after >= 0 AND full_after::bigint - full_delta >= 0 AND empty_after::bigint - empty_delta >= 0");
                    table.CheckConstraint("ck_unit_stock_movement_direction", "kind = 'count' OR (kind = 'entry' AND full_delta >= 0 AND empty_delta >= 0 AND (full_delta > 0 OR empty_delta > 0)) OR (kind = 'exit' AND full_delta <= 0 AND empty_delta <= 0 AND (full_delta < 0 OR empty_delta < 0))");
                    table.CheckConstraint("ck_unit_stock_movement_kind", "kind IN ('entry','exit','count')");
                    table.ForeignKey(
                        name: "FK_unit_stock_movements_catalog_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalTable: "catalog_products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_unit_stock_movements_tenant_memberships_tenant_id_actor_mem~",
                        columns: x => new { x.tenant_id, x.actor_membership_id },
                        principalTable: "tenant_memberships",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_unit_stock_movements_units_tenant_id_unit_id",
                        columns: x => new { x.tenant_id, x.unit_id },
                        principalTable: "units",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_unit_stock_balances_tenant_id_product_id",
                table: "unit_stock_balances",
                columns: new[] { "tenant_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "IX_unit_stock_movements_tenant_id_actor_membership_id",
                table: "unit_stock_movements",
                columns: new[] { "tenant_id", "actor_membership_id" });

            migrationBuilder.CreateIndex(
                name: "IX_unit_stock_movements_tenant_id_product_id",
                table: "unit_stock_movements",
                columns: new[] { "tenant_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "IX_unit_stock_movements_tenant_id_unit_id_occurred_at_id",
                table: "unit_stock_movements",
                columns: new[] { "tenant_id", "unit_id", "occurred_at", "id" });
            foreach (var table in new[] { "unit_stock_balances", "unit_stock_movements" })
            {
                migrationBuilder.Sql($"""
                    ALTER TABLE {table} ENABLE ROW LEVEL SECURITY;
                    ALTER TABLE {table} FORCE ROW LEVEL SECURITY;
                    CREATE POLICY tenant_select ON {table} FOR SELECT USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                    CREATE POLICY tenant_insert ON {table} FOR INSERT WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                    CREATE POLICY tenant_update ON {table} FOR UPDATE USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                    CREATE POLICY tenant_delete ON {table} FOR DELETE USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                    """);
            }
            migrationBuilder.Sql("""
                CREATE FUNCTION reject_unit_stock_movement_mutation() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN RAISE EXCEPTION 'Stock movements are immutable' USING ERRCODE = '23514'; END;
                $$;
                CREATE TRIGGER unit_stock_movement_immutable BEFORE UPDATE OR DELETE ON unit_stock_movements
                    FOR EACH ROW EXECUTE FUNCTION reject_unit_stock_movement_mutation();
                ALTER TABLE tenant_roles NO FORCE ROW LEVEL SECURITY;
                ALTER TABLE role_permissions NO FORCE ROW LEVEL SECURITY;
                INSERT INTO role_permissions (tenant_id,role_id,permission)
                    SELECT tenant_id,id,'inventory.read' FROM tenant_roles WHERE name IN ('Administrador','Atendente') ON CONFLICT DO NOTHING;
                INSERT INTO role_permissions (tenant_id,role_id,permission)
                    SELECT tenant_id,id,'inventory.manage' FROM tenant_roles WHERE name='Administrador' ON CONFLICT DO NOTHING;
                ALTER TABLE tenant_roles FORCE ROW LEVEL SECURITY;
                ALTER TABLE role_permissions FORCE ROW LEVEL SECURITY;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE role_permissions NO FORCE ROW LEVEL SECURITY;
                DELETE FROM role_permissions WHERE permission IN ('inventory.read','inventory.manage');
                ALTER TABLE role_permissions FORCE ROW LEVEL SECURITY;
                """);
            migrationBuilder.DropTable(
                name: "unit_stock_balances");

            migrationBuilder.DropTable(
                name: "unit_stock_movements");
            migrationBuilder.Sql("DROP FUNCTION reject_unit_stock_movement_mutation();");
        }
    }
}
