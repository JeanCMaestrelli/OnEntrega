using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OrderQueue : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "orders",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<long>(type: "bigint", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_address_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    customer_phone_number = table.Column<string>(type: "character varying(11)", maxLength: 11, nullable: false),
                    delivery_label = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    delivery_postal_code = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    delivery_street = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    delivery_number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    delivery_neighborhood = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    delivery_city = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    delivery_state = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    delivery_complement = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    delivery_reference = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    payment_timing = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    payment_method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    allow_pay_later_snapshot = table.Column<bool>(type: "boolean", nullable: false),
                    credit_policy_version = table.Column<long>(type: "bigint", nullable: false),
                    allow_container_return_later_snapshot = table.Column<bool>(type: "boolean", nullable: false),
                    container_policy_version = table.Column<long>(type: "bigint", nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    total = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancellation_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_orders", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_order_payment", "total > 0 AND credit_policy_version > 0 AND container_policy_version > 0 AND source IN ('phone','whatsapp','other') AND payment_timing IN ('on_delivery','later') AND payment_method IN ('cash','card','pix','unspecified') AND (payment_timing <> 'later' OR allow_pay_later_snapshot)");
                    table.CheckConstraint("ck_order_state", "status IN ('pending','cancelled') AND version > 0 AND number > 0 AND (status = 'cancelled') = (cancelled_at IS NOT NULL) AND (status = 'cancelled') = (cancellation_reason IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_orders_customer_addresses_tenant_id_customer_address_id",
                        columns: x => new { x.tenant_id, x.customer_address_id },
                        principalTable: "customer_addresses",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_orders_customers_tenant_id_customer_id",
                        columns: x => new { x.tenant_id, x.customer_id },
                        principalTable: "customers",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_orders_units_tenant_id_unit_id",
                        columns: x => new { x.tenant_id, x.unit_id },
                        principalTable: "units",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "order_events",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    actor_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    request_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    snapshot_json = table.Column<string>(type: "jsonb", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_order_events", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_order_event", "version > 0 AND kind IN ('created','updated','cancelled')");
                    table.ForeignKey(
                        name: "FK_order_events_orders_tenant_id_order_id",
                        columns: x => new { x.tenant_id, x.order_id },
                        principalTable: "orders",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_order_events_tenant_memberships_tenant_id_actor_membership_~",
                        columns: x => new { x.tenant_id, x.actor_membership_id },
                        principalTable: "tenant_memberships",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "order_items",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    product_name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    product_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    product_version = table.Column<long>(type: "bigint", nullable: false),
                    mode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    deferred_container_quantity = table.Column<int>(type: "integer", nullable: false),
                    unit_price = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    line_total = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_order_items", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_order_item", "quantity > 0 AND position >= 0 AND product_version > 0 AND unit_price > 0 AND line_total = quantity * unit_price AND deferred_container_quantity >= 0 AND deferred_container_quantity <= quantity AND mode IN ('exchange','full_container','empty_container') AND (mode = 'exchange' OR deferred_container_quantity = 0)");
                    table.ForeignKey(
                        name: "FK_order_items_catalog_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalTable: "catalog_products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_order_items_orders_tenant_id_order_id",
                        columns: x => new { x.tenant_id, x.order_id },
                        principalTable: "orders",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_order_events_tenant_id_actor_membership_id",
                table: "order_events",
                columns: new[] { "tenant_id", "actor_membership_id" });

            migrationBuilder.CreateIndex(
                name: "IX_order_events_tenant_id_order_id_version",
                table: "order_events",
                columns: new[] { "tenant_id", "order_id", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_order_items_tenant_id_order_id_product_id_mode",
                table: "order_items",
                columns: new[] { "tenant_id", "order_id", "product_id", "mode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_order_items_tenant_id_product_id",
                table: "order_items",
                columns: new[] { "tenant_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "IX_orders_tenant_id_customer_address_id",
                table: "orders",
                columns: new[] { "tenant_id", "customer_address_id" });

            migrationBuilder.CreateIndex(
                name: "IX_orders_tenant_id_customer_id",
                table: "orders",
                columns: new[] { "tenant_id", "customer_id" });

            migrationBuilder.CreateIndex(
                name: "IX_orders_tenant_id_number",
                table: "orders",
                columns: new[] { "tenant_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_orders_tenant_id_unit_id_created_at_id",
                table: "orders",
                columns: new[] { "tenant_id", "unit_id", "created_at", "id" });
            foreach (var table in new[] { "orders", "order_items", "order_events" })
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
                CREATE FUNCTION protect_order_history() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_TABLE_NAME = 'order_events' OR TG_OP = 'DELETE' THEN
                        RAISE EXCEPTION 'Order history is immutable' USING ERRCODE = '23514';
                    END IF;
                    IF OLD.status <> 'pending' OR NEW.version <> OLD.version + 1
                        OR ROW(NEW.tenant_id,NEW.id,NEW.number,NEW.unit_id,NEW.created_at) IS DISTINCT FROM ROW(OLD.tenant_id,OLD.id,OLD.number,OLD.unit_id,OLD.created_at) THEN
                        RAISE EXCEPTION 'Order origin is immutable; only pending orders can change' USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER order_history BEFORE UPDATE OR DELETE ON orders FOR EACH ROW EXECUTE FUNCTION protect_order_history();
                CREATE TRIGGER order_event_history BEFORE UPDATE OR DELETE ON order_events FOR EACH ROW EXECUTE FUNCTION protect_order_history();
                ALTER TABLE tenant_roles NO FORCE ROW LEVEL SECURITY;
                ALTER TABLE role_permissions NO FORCE ROW LEVEL SECURITY;
                INSERT INTO role_permissions (tenant_id,role_id,permission)
                    SELECT tenant_id,id,'orders.read' FROM tenant_roles WHERE name IN ('Administrador','Atendente') ON CONFLICT DO NOTHING;
                INSERT INTO role_permissions (tenant_id,role_id,permission)
                    SELECT tenant_id,id,'orders.manage' FROM tenant_roles WHERE name IN ('Administrador','Atendente') ON CONFLICT DO NOTHING;
                ALTER TABLE tenant_roles FORCE ROW LEVEL SECURITY;
                ALTER TABLE role_permissions FORCE ROW LEVEL SECURITY;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE role_permissions NO FORCE ROW LEVEL SECURITY;
                DELETE FROM role_permissions WHERE permission IN ('orders.read','orders.manage');
                ALTER TABLE role_permissions FORCE ROW LEVEL SECURITY;
                """);
            migrationBuilder.DropTable(
                name: "order_events");

            migrationBuilder.DropTable(
                name: "order_items");

            migrationBuilder.DropTable(
                name: "orders");
            migrationBuilder.Sql("DROP FUNCTION protect_order_history();");
        }
    }
}
