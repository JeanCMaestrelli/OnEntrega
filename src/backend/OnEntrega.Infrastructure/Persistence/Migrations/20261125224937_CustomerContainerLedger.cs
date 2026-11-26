using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CustomerContainerLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "allow_container_return_later",
                table: "customers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "container_policy_version",
                table: "customers",
                type: "bigint",
                nullable: false,
                defaultValue: 1L);

            migrationBuilder.CreateTable(
                name: "customer_container_debts",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    returned_quantity = table.Column<int>(type: "integer", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    policy_version = table.Column<long>(type: "bigint", nullable: false),
                    reference = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_customer_container_debts", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_container_debt_quantities", "quantity > 0 AND returned_quantity >= 0 AND returned_quantity <= quantity AND version > 0 AND policy_version > 0");
                    table.ForeignKey(
                        name: "FK_customer_container_debts_catalog_products_tenant_id_product~",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalTable: "catalog_products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_container_debts_customers_tenant_id_customer_id",
                        columns: x => new { x.tenant_id, x.customer_id },
                        principalTable: "customers",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_container_debts_units_tenant_id_unit_id",
                        columns: x => new { x.tenant_id, x.unit_id },
                        principalTable: "units",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "customer_container_entries",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    debt_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    pending_after = table.Column<int>(type: "integer", nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    request_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    actor_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    stock_movement_id = table.Column<Guid>(type: "uuid", nullable: true),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_customer_container_entries", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_container_entry_kind", "quantity > 0 AND pending_after >= 0 AND ((kind = 'pending' AND pending_after = quantity AND stock_movement_id IS NULL) OR (kind = 'return' AND stock_movement_id IS NOT NULL))");
                    table.ForeignKey(
                        name: "FK_customer_container_entries_customer_container_debts_tenant_~",
                        columns: x => new { x.tenant_id, x.debt_id },
                        principalTable: "customer_container_debts",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_container_entries_tenant_memberships_tenant_id_act~",
                        columns: x => new { x.tenant_id, x.actor_membership_id },
                        principalTable: "tenant_memberships",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_container_entries_unit_stock_movements_tenant_id_s~",
                        columns: x => new { x.tenant_id, x.stock_movement_id },
                        principalTable: "unit_stock_movements",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_customer_container_debts_tenant_id_customer_id_unit_id_crea~",
                table: "customer_container_debts",
                columns: new[] { "tenant_id", "customer_id", "unit_id", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_container_debts_tenant_id_product_id",
                table: "customer_container_debts",
                columns: new[] { "tenant_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_container_debts_tenant_id_unit_id",
                table: "customer_container_debts",
                columns: new[] { "tenant_id", "unit_id" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_container_entries_tenant_id_actor_membership_id",
                table: "customer_container_entries",
                columns: new[] { "tenant_id", "actor_membership_id" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_container_entries_tenant_id_debt_id_occurred_at_id",
                table: "customer_container_entries",
                columns: new[] { "tenant_id", "debt_id", "occurred_at", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_container_entries_tenant_id_stock_movement_id",
                table: "customer_container_entries",
                columns: new[] { "tenant_id", "stock_movement_id" },
                unique: true);
            foreach (var table in new[] { "customer_container_debts", "customer_container_entries" })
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
                CREATE FUNCTION protect_container_history() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_TABLE_NAME = 'customer_container_entries' OR TG_OP = 'DELETE' THEN
                        RAISE EXCEPTION 'Container history is immutable' USING ERRCODE = '23514';
                    END IF;
                    IF ROW(NEW.tenant_id, NEW.id, NEW.customer_id, NEW.unit_id, NEW.product_id, NEW.quantity, NEW.policy_version, NEW.reference, NEW.created_at)
                        IS DISTINCT FROM ROW(OLD.tenant_id, OLD.id, OLD.customer_id, OLD.unit_id, OLD.product_id, OLD.quantity, OLD.policy_version, OLD.reference, OLD.created_at)
                        OR NEW.returned_quantity < OLD.returned_quantity OR NEW.version <> OLD.version + 1 THEN
                        RAISE EXCEPTION 'Container debt origin is immutable' USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER container_debt_history BEFORE UPDATE OR DELETE ON customer_container_debts FOR EACH ROW EXECUTE FUNCTION protect_container_history();
                CREATE TRIGGER container_entry_history BEFORE UPDATE OR DELETE ON customer_container_entries FOR EACH ROW EXECUTE FUNCTION protect_container_history();
                ALTER TABLE tenant_roles NO FORCE ROW LEVEL SECURITY;
                ALTER TABLE role_permissions NO FORCE ROW LEVEL SECURITY;
                INSERT INTO role_permissions (tenant_id,role_id,permission)
                    SELECT tenant_id,id,'customers.containers.read' FROM tenant_roles WHERE name IN ('Administrador','Atendente') ON CONFLICT DO NOTHING;
                INSERT INTO role_permissions (tenant_id,role_id,permission)
                    SELECT tenant_id,id,'customers.containers.manage' FROM tenant_roles WHERE name='Administrador' ON CONFLICT DO NOTHING;
                INSERT INTO role_permissions (tenant_id,role_id,permission)
                    SELECT tenant_id,id,'customers.containers.policy.manage' FROM tenant_roles WHERE name='Administrador' ON CONFLICT DO NOTHING;
                ALTER TABLE tenant_roles FORCE ROW LEVEL SECURITY;
                ALTER TABLE role_permissions FORCE ROW LEVEL SECURITY;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE role_permissions NO FORCE ROW LEVEL SECURITY;
                DELETE FROM role_permissions WHERE permission IN ('customers.containers.read','customers.containers.manage','customers.containers.policy.manage');
                ALTER TABLE role_permissions FORCE ROW LEVEL SECURITY;
                """);
            migrationBuilder.DropTable(
                name: "customer_container_entries");

            migrationBuilder.DropTable(
                name: "customer_container_debts");
            migrationBuilder.Sql("DROP FUNCTION protect_container_history();");

            migrationBuilder.DropColumn(
                name: "allow_container_return_later",
                table: "customers");

            migrationBuilder.DropColumn(
                name: "container_policy_version",
                table: "customers");
        }
    }
}
