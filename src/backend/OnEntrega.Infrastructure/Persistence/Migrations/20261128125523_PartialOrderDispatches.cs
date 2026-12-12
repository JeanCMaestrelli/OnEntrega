using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PartialOrderDispatches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_orders_tenant_id_unit_id_id",
                table: "orders",
                columns: new[] { "tenant_id", "unit_id", "id" });

            migrationBuilder.CreateTable(
                name: "order_dispatches",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    shift_id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    driver_name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    vehicle_name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    vehicle_plate = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: false),
                    assigned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    withdrawn_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    withdrawal_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_order_dispatches", x => new { x.tenant_id, x.id });
                    table.UniqueConstraint("AK_order_dispatches_tenant_id_order_id_id", x => new { x.tenant_id, x.order_id, x.id });
                    table.CheckConstraint("ck_dispatch_state", "number > 0 AND version > 0 AND status IN ('assigned','withdrawn') AND (status = 'withdrawn') = (withdrawn_at IS NOT NULL) AND (status = 'withdrawn') = (withdrawal_reason IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_order_dispatches_operational_shifts_tenant_id_unit_id_shift~",
                        columns: x => new { x.tenant_id, x.unit_id, x.shift_id },
                        principalTable: "operational_shifts",
                        principalColumns: new[] { "tenant_id", "unit_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_order_dispatches_orders_tenant_id_unit_id_order_id",
                        columns: x => new { x.tenant_id, x.unit_id, x.order_id },
                        principalTable: "orders",
                        principalColumns: new[] { "tenant_id", "unit_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_order_dispatches_tenant_memberships_tenant_id_actor_members~",
                        columns: x => new { x.tenant_id, x.actor_membership_id },
                        principalTable: "tenant_memberships",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "order_dispatch_items",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    dispatch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    product_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    mode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    product_version = table.Column<long>(type: "bigint", nullable: false),
                    unit_price = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    deferred_container_quantity = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_order_dispatch_items", x => new { x.tenant_id, x.dispatch_id, x.order_item_id });
                    table.CheckConstraint("ck_dispatch_item_quantity", "quantity > 0 AND position >= 0 AND product_version > 0 AND unit_price > 0 AND mode IN ('exchange','full_container','empty_container') AND deferred_container_quantity >= 0 AND deferred_container_quantity <= quantity AND (mode = 'exchange' OR deferred_container_quantity = 0)");
                    table.ForeignKey(
                        name: "FK_order_dispatch_items_catalog_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalTable: "catalog_products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_order_dispatch_items_order_dispatches_tenant_id_order_id_di~",
                        columns: x => new { x.tenant_id, x.order_id, x.dispatch_id },
                        principalTable: "order_dispatches",
                        principalColumns: new[] { "tenant_id", "order_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_order_dispatch_items_tenant_id_order_id_dispatch_id",
                table: "order_dispatch_items",
                columns: new[] { "tenant_id", "order_id", "dispatch_id" });

            migrationBuilder.CreateIndex(
                name: "IX_order_dispatch_items_tenant_id_product_id",
                table: "order_dispatch_items",
                columns: new[] { "tenant_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "ix_dispatches_shift_assigned",
                table: "order_dispatches",
                columns: new[] { "tenant_id", "shift_id", "assigned_at", "id" },
                filter: "status = 'assigned'");

            migrationBuilder.CreateIndex(
                name: "IX_order_dispatches_tenant_id_actor_membership_id",
                table: "order_dispatches",
                columns: new[] { "tenant_id", "actor_membership_id" });

            migrationBuilder.CreateIndex(
                name: "IX_order_dispatches_tenant_id_order_id_number",
                table: "order_dispatches",
                columns: new[] { "tenant_id", "order_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_order_dispatches_tenant_id_unit_id_order_id",
                table: "order_dispatches",
                columns: new[] { "tenant_id", "unit_id", "order_id" });

            migrationBuilder.CreateIndex(
                name: "IX_order_dispatches_tenant_id_unit_id_shift_id",
                table: "order_dispatches",
                columns: new[] { "tenant_id", "unit_id", "shift_id" });
            migrationBuilder.Sql("""
                INSERT INTO order_dispatches (tenant_id,id,order_id,unit_id,number,shift_id,actor_membership_id,driver_name,vehicle_name,vehicle_plate,assigned_at,status,version)
                SELECT tenant_id,id,id,unit_id,1,assigned_shift_id,assigned_by_membership_id,assigned_driver_name,assigned_vehicle_name,assigned_vehicle_plate,assigned_at,'assigned',1
                FROM orders WHERE status = 'assigned';
                INSERT INTO order_dispatch_items (tenant_id,dispatch_id,order_item_id,order_id,product_id,product_name,product_code,mode,product_version,unit_price,position,quantity,deferred_container_quantity)
                SELECT i.tenant_id,i.order_id,i.id,i.order_id,i.product_id,i.product_name,i.product_code,i.mode,i.product_version,i.unit_price,i.position,i.quantity,i.deferred_container_quantity
                FROM order_items i JOIN orders o ON o.tenant_id=i.tenant_id AND o.id=i.order_id WHERE o.status='assigned';

                CREATE OR REPLACE FUNCTION protect_order_history() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE mutable_assignment text[] := ARRAY['status','version','updated_at','assigned_shift_id','assigned_by_membership_id','assigned_at','assigned_driver_name','assigned_vehicle_name','assigned_vehicle_plate'];
                BEGIN
                    IF TG_TABLE_NAME = 'order_events' OR TG_OP = 'DELETE' THEN
                        RAISE EXCEPTION 'Order history is immutable' USING ERRCODE = '23514';
                    END IF;
                    IF OLD.status NOT IN ('pending','assigned') OR NEW.version <> OLD.version + 1
                        OR ROW(NEW.tenant_id,NEW.id,NEW.number,NEW.unit_id,NEW.created_at) IS DISTINCT FROM ROW(OLD.tenant_id,OLD.id,OLD.number,OLD.unit_id,OLD.created_at) THEN
                        RAISE EXCEPTION 'Order origin and version are protected' USING ERRCODE = '23514';
                    END IF;
                    IF OLD.status = 'assigned' AND (NEW.status NOT IN ('pending','assigned')
                        OR (to_jsonb(NEW) - mutable_assignment) IS DISTINCT FROM (to_jsonb(OLD) - mutable_assignment)) THEN
                        RAISE EXCEPTION 'Assigned commercial data is protected' USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END; $$;

                CREATE FUNCTION protect_order_dispatch() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'Dispatch history is immutable' USING ERRCODE = '23514'; END IF;
                    IF OLD.status <> 'assigned' OR NEW.status <> 'withdrawn' OR NEW.version <> OLD.version + 1
                        OR (to_jsonb(NEW) - ARRAY['status','version','withdrawn_at','withdrawal_reason']) IS DISTINCT FROM
                           (to_jsonb(OLD) - ARRAY['status','version','withdrawn_at','withdrawal_reason']) THEN
                        RAISE EXCEPTION 'Only withdrawal is allowed' USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END; $$;
                CREATE TRIGGER order_dispatch_protected BEFORE UPDATE OR DELETE ON order_dispatches
                    FOR EACH ROW EXECUTE FUNCTION protect_order_dispatch();

                CREATE FUNCTION validate_order_dispatch_item() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE source order_items%ROWTYPE; allocated bigint; deferred bigint;
                BEGIN
                    PERFORM 1 FROM orders WHERE tenant_id=NEW.tenant_id AND id=NEW.order_id FOR UPDATE;
                    SELECT * INTO source FROM order_items WHERE tenant_id=NEW.tenant_id AND order_id=NEW.order_id AND id=NEW.order_item_id;
                    IF NOT FOUND OR ROW(NEW.product_id,NEW.product_name,NEW.product_code,NEW.mode,NEW.product_version,NEW.unit_price,NEW.position)
                        IS DISTINCT FROM ROW(source.product_id,source.product_name,source.product_code,source.mode,source.product_version,source.unit_price,source.position)
                        OR NOT EXISTS (SELECT 1 FROM order_dispatches WHERE tenant_id=NEW.tenant_id AND order_id=NEW.order_id AND id=NEW.dispatch_id AND status='assigned') THEN
                        RAISE EXCEPTION 'Dispatch item must match its original order' USING ERRCODE = '23514';
                    END IF;
                    SELECT coalesce(sum(i.quantity),0),coalesce(sum(i.deferred_container_quantity),0) INTO allocated,deferred
                    FROM order_dispatch_items i JOIN order_dispatches d ON d.tenant_id=i.tenant_id AND d.id=i.dispatch_id AND d.order_id=i.order_id
                    WHERE i.tenant_id=NEW.tenant_id AND i.order_id=NEW.order_id AND i.order_item_id=NEW.order_item_id AND d.status='assigned';
                    IF allocated+NEW.quantity > source.quantity OR deferred+NEW.deferred_container_quantity > source.deferred_container_quantity
                        OR allocated-deferred+NEW.quantity-NEW.deferred_container_quantity > source.quantity-source.deferred_container_quantity THEN
                        RAISE EXCEPTION 'Dispatch exceeds remaining order quantity' USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END; $$;
                CREATE TRIGGER order_dispatch_item_valid BEFORE INSERT ON order_dispatch_items
                    FOR EACH ROW EXECUTE FUNCTION validate_order_dispatch_item();
                CREATE TRIGGER order_dispatch_item_immutable BEFORE UPDATE OR DELETE ON order_dispatch_items
                    FOR EACH ROW EXECUTE FUNCTION reject_unit_stock_movement_mutation();
                """);
            foreach (var table in new[] { "order_dispatches", "order_dispatch_items" })
            {
                migrationBuilder.Sql($"""
                    ALTER TABLE {table} ENABLE ROW LEVEL SECURITY;
                    ALTER TABLE {table} FORCE ROW LEVEL SECURITY;
                    CREATE POLICY tenant_select ON {table} FOR SELECT USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                    CREATE POLICY tenant_insert ON {table} FOR INSERT WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                    """);
            }
            migrationBuilder.Sql("""
                CREATE POLICY tenant_update ON order_dispatches FOR UPDATE USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM order_dispatches WHERE number > 1 OR status <> 'assigned')
                        OR EXISTS (SELECT 1 FROM order_dispatch_items d LEFT JOIN order_items i
                            ON i.tenant_id=d.tenant_id AND i.order_id=d.order_id AND i.id=d.order_item_id
                            WHERE i.id IS NULL OR d.quantity <> i.quantity OR d.deferred_container_quantity <> i.deferred_container_quantity)
                        OR EXISTS (SELECT 1 FROM order_items i JOIN order_dispatches d ON d.tenant_id=i.tenant_id AND d.order_id=i.order_id
                            WHERE NOT EXISTS (SELECT 1 FROM order_dispatch_items di WHERE di.tenant_id=d.tenant_id AND di.dispatch_id=d.id AND di.order_item_id=i.id)) THEN
                        RAISE EXCEPTION 'Preserve partial delivery history before downgrading';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "order_dispatch_items");

            migrationBuilder.DropTable(
                name: "order_dispatches");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_orders_tenant_id_unit_id_id",
                table: "orders");
            migrationBuilder.Sql("DROP FUNCTION protect_order_dispatch(); DROP FUNCTION validate_order_dispatch_item();");
        }
    }
}
