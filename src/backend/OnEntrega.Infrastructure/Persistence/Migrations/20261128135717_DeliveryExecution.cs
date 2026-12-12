using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DeliveryExecution : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_shift_cargo_movements_tenant_id_unit_id_shift_id",
                table: "shift_cargo_movements");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cargo_movement",
                table: "shift_cargo_movements");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cargo_stock_reference",
                table: "shift_cargo_movements");

            migrationBuilder.DropCheckConstraint(
                name: "ck_order_assignment",
                table: "orders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_order_state",
                table: "orders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_order_event",
                table: "order_events");

            migrationBuilder.DropIndex(
                name: "ix_dispatches_shift_assigned",
                table: "order_dispatches");

            migrationBuilder.DropIndex(
                name: "IX_order_dispatches_tenant_id_unit_id_shift_id",
                table: "order_dispatches");

            migrationBuilder.DropCheckConstraint(
                name: "ck_dispatch_state",
                table: "order_dispatches");

            migrationBuilder.DropIndex(
                name: "IX_customer_container_debts_tenant_id_unit_id",
                table: "customer_container_debts");

            migrationBuilder.AlterColumn<Guid>(
                name: "stock_movement_id",
                table: "shift_cargo_movements",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "dispatch_id",
                table: "shift_cargo_movements",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "delivered_at",
                table: "orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "delivered_amount",
                table: "order_dispatches",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "delivered_at",
                table: "order_dispatches",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "delivered_on_device_at",
                table: "order_dispatches",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "paid_amount",
                table: "order_dispatches",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "payment_method",
                table: "order_dispatches",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "started_at",
                table: "order_dispatches",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "started_on_device_at",
                table: "order_dispatches",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "collected_quantity",
                table: "order_dispatch_items",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "delivered_quantity",
                table: "order_dispatch_items",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "dispatch_id",
                table: "customer_container_debts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_order_dispatches_tenant_id_unit_id_id",
                table: "order_dispatches",
                columns: new[] { "tenant_id", "unit_id", "id" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_order_dispatches_tenant_id_unit_id_shift_id_id",
                table: "order_dispatches",
                columns: new[] { "tenant_id", "unit_id", "shift_id", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_shift_cargo_movements_tenant_id_dispatch_id_product_id",
                table: "shift_cargo_movements",
                columns: new[] { "tenant_id", "dispatch_id", "product_id" },
                unique: true,
                filter: "dispatch_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_shift_cargo_movements_tenant_id_unit_id_shift_id_dispatch_id",
                table: "shift_cargo_movements",
                columns: new[] { "tenant_id", "unit_id", "shift_id", "dispatch_id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_cargo_movement",
                table: "shift_cargo_movements",
                sql: "full_after >= 0 AND empty_after >= 0 AND full_after::bigint - full_delta >= 0 AND empty_after::bigint - empty_delta >= 0 AND ((kind = 'load' AND full_delta >= 0 AND empty_delta >= 0 AND (full_delta > 0 OR empty_delta > 0)) OR (kind = 'return' AND full_delta <= 0 AND empty_delta <= 0 AND (full_delta < 0 OR empty_delta < 0)) OR (kind = 'delivery' AND full_delta <= 0 AND (full_delta <> 0 OR empty_delta <> 0)))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_cargo_stock_reference",
                table: "shift_cargo_movements",
                sql: "(kind = 'delivery' AND stock_movement_id IS NULL AND dispatch_id IS NOT NULL) OR (kind <> 'delivery' AND stock_movement_id IS NOT NULL AND stock_movement_id = id AND dispatch_id IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_order_assignment",
                table: "orders",
                sql: "(status IN ('assigned','in_delivery','delivered')) = (assigned_shift_id IS NOT NULL) AND (assigned_shift_id IS NOT NULL) = (assigned_by_membership_id IS NOT NULL) AND (assigned_shift_id IS NOT NULL) = (assigned_at IS NOT NULL) AND (assigned_shift_id IS NOT NULL) = (assigned_driver_name IS NOT NULL) AND (assigned_shift_id IS NOT NULL) = (assigned_vehicle_name IS NOT NULL) AND (assigned_shift_id IS NOT NULL) = (assigned_vehicle_plate IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_order_state",
                table: "orders",
                sql: "status IN ('pending','assigned','in_delivery','delivered','cancelled') AND version > 0 AND number > 0 AND (status = 'cancelled') = (cancelled_at IS NOT NULL) AND (status = 'cancelled') = (cancellation_reason IS NOT NULL) AND (status = 'delivered') = (delivered_at IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_order_event",
                table: "order_events",
                sql: "version > 0 AND kind IN ('created','updated','cancelled','assigned','unassigned','started','delivered')");

            migrationBuilder.CreateIndex(
                name: "ix_dispatches_shift_assigned",
                table: "order_dispatches",
                columns: new[] { "tenant_id", "shift_id", "assigned_at", "id" },
                filter: "status IN ('assigned','in_delivery')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_dispatch_payment",
                table: "order_dispatches",
                sql: "delivered_amount >= 0 AND paid_amount >= 0 AND paid_amount <= delivered_amount AND (status = 'delivered' OR (paid_amount = 0 AND delivered_amount = 0 AND payment_method IS NULL)) AND (paid_amount = 0 OR (payment_method IS NOT NULL AND payment_method IN ('cash','card','pix'))) AND (status <> 'delivered' OR delivered_amount > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_dispatch_state",
                table: "order_dispatches",
                sql: "number > 0 AND version > 0 AND status IN ('assigned','withdrawn','in_delivery','delivered') AND (status = 'withdrawn') = (withdrawn_at IS NOT NULL) AND (status = 'withdrawn') = (withdrawal_reason IS NOT NULL) AND (status IN ('in_delivery','delivered')) = (started_at IS NOT NULL) AND (started_at IS NOT NULL) = (started_on_device_at IS NOT NULL) AND (status = 'delivered') = (delivered_at IS NOT NULL) AND (delivered_at IS NOT NULL) = (delivered_on_device_at IS NOT NULL) AND (delivered_at IS NULL OR delivered_at >= started_at)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_dispatch_item_delivered",
                table: "order_dispatch_items",
                sql: "(delivered_quantity IS NULL) = (collected_quantity IS NULL) AND (delivered_quantity IS NULL OR (delivered_quantity >= 0 AND delivered_quantity <= quantity AND collected_quantity >= 0 AND collected_quantity <= delivered_quantity AND ((mode = 'exchange' AND delivered_quantity-collected_quantity <= deferred_container_quantity) OR (mode <> 'exchange' AND collected_quantity = 0))))");

            migrationBuilder.CreateIndex(
                name: "IX_customer_container_debts_tenant_id_dispatch_id_product_id",
                table: "customer_container_debts",
                columns: new[] { "tenant_id", "dispatch_id", "product_id" },
                unique: true,
                filter: "dispatch_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_customer_container_debts_tenant_id_unit_id_dispatch_id",
                table: "customer_container_debts",
                columns: new[] { "tenant_id", "unit_id", "dispatch_id" });

            migrationBuilder.AddForeignKey(
                name: "FK_customer_container_debts_order_dispatches_tenant_id_unit_id~",
                table: "customer_container_debts",
                columns: new[] { "tenant_id", "unit_id", "dispatch_id" },
                principalTable: "order_dispatches",
                principalColumns: new[] { "tenant_id", "unit_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_shift_cargo_movements_order_dispatches_tenant_id_unit_id_sh~",
                table: "shift_cargo_movements",
                columns: new[] { "tenant_id", "unit_id", "shift_id", "dispatch_id" },
                principalTable: "order_dispatches",
                principalColumns: new[] { "tenant_id", "unit_id", "shift_id", "id" },
                onDelete: ReferentialAction.Restrict);
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION protect_order_history() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE mutable text[] := ARRAY['status','version','updated_at','delivered_at','assigned_shift_id','assigned_by_membership_id','assigned_at','assigned_driver_name','assigned_vehicle_name','assigned_vehicle_plate'];
                BEGIN
                    IF TG_TABLE_NAME = 'order_events' THEN RAISE EXCEPTION 'Order history is immutable' USING ERRCODE='23514'; END IF;
                    IF TG_OP = 'DELETE' OR OLD.status IN ('cancelled','delivered') OR NEW.version <> OLD.version+1
                        OR ROW(NEW.tenant_id,NEW.id,NEW.number,NEW.unit_id,NEW.created_at) IS DISTINCT FROM ROW(OLD.tenant_id,OLD.id,OLD.number,OLD.unit_id,OLD.created_at) THEN
                        RAISE EXCEPTION 'Order origin and version are protected' USING ERRCODE='23514';
                    END IF;
                    IF OLD.status <> 'pending' AND (NEW.status NOT IN ('pending','assigned','in_delivery','delivered')
                        OR (to_jsonb(NEW)-mutable) IS DISTINCT FROM (to_jsonb(OLD)-mutable)) THEN
                        RAISE EXCEPTION 'Commercial data is protected' USING ERRCODE='23514';
                    END IF;
                    RETURN NEW;
                END; $$;
                CREATE OR REPLACE FUNCTION protect_order_dispatch() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE mutable text[];
                BEGIN
                    IF TG_OP='DELETE' OR NEW.version <> OLD.version+1 THEN RAISE EXCEPTION 'Dispatch history is protected' USING ERRCODE='23514'; END IF;
                    IF OLD.status='assigned' AND NEW.status='withdrawn' THEN mutable:=ARRAY['status','version','withdrawn_at','withdrawal_reason'];
                    ELSIF OLD.status='assigned' AND NEW.status='in_delivery' THEN mutable:=ARRAY['status','version','started_at','started_on_device_at'];
                    ELSIF OLD.status='in_delivery' AND NEW.status='delivered' THEN mutable:=ARRAY['status','version','delivered_at','delivered_on_device_at','delivered_amount','paid_amount','payment_method'];
                    ELSE RAISE EXCEPTION 'Invalid dispatch transition' USING ERRCODE='23514'; END IF;
                    IF (to_jsonb(NEW)-mutable) IS DISTINCT FROM (to_jsonb(OLD)-mutable) THEN RAISE EXCEPTION 'Dispatch origin is immutable' USING ERRCODE='23514'; END IF;
                    RETURN NEW;
                END; $$;
                CREATE OR REPLACE FUNCTION validate_order_dispatch_item() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE source order_items%ROWTYPE; allocated bigint; deferred bigint;
                BEGIN
                    PERFORM 1 FROM orders WHERE tenant_id=NEW.tenant_id AND id=NEW.order_id FOR UPDATE;
                    SELECT * INTO source FROM order_items WHERE tenant_id=NEW.tenant_id AND order_id=NEW.order_id AND id=NEW.order_item_id;
                    IF NOT FOUND OR ROW(NEW.product_id,NEW.product_name,NEW.product_code,NEW.mode,NEW.product_version,NEW.unit_price,NEW.position)
                        IS DISTINCT FROM ROW(source.product_id,source.product_name,source.product_code,source.mode,source.product_version,source.unit_price,source.position)
                        OR NEW.delivered_quantity IS NOT NULL OR NEW.collected_quantity IS NOT NULL
                        OR NOT EXISTS (SELECT 1 FROM order_dispatches WHERE tenant_id=NEW.tenant_id AND order_id=NEW.order_id AND id=NEW.dispatch_id AND status='assigned') THEN
                        RAISE EXCEPTION 'Dispatch item must match its order' USING ERRCODE='23514'; END IF;
                    SELECT coalesce(sum(coalesce(i.delivered_quantity,i.quantity)),0),
                        coalesce(sum(CASE WHEN i.mode <> 'exchange' THEN 0 WHEN i.delivered_quantity IS NULL THEN i.deferred_container_quantity ELSE i.delivered_quantity-i.collected_quantity END),0)
                        INTO allocated,deferred FROM order_dispatch_items i JOIN order_dispatches d ON d.tenant_id=i.tenant_id AND d.id=i.dispatch_id AND d.order_id=i.order_id
                        WHERE i.tenant_id=NEW.tenant_id AND i.order_id=NEW.order_id AND i.order_item_id=NEW.order_item_id AND d.status<>'withdrawn';
                    IF allocated+NEW.quantity > source.quantity OR deferred+NEW.deferred_container_quantity > source.deferred_container_quantity THEN
                        RAISE EXCEPTION 'Dispatch exceeds remaining quantity' USING ERRCODE='23514'; END IF;
                    RETURN NEW;
                END; $$;
                CREATE FUNCTION protect_delivery_outcome() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP='DELETE' OR OLD.delivered_quantity IS NOT NULL OR NEW.delivered_quantity IS NULL
                        OR (to_jsonb(NEW)-ARRAY['delivered_quantity','collected_quantity']) IS DISTINCT FROM (to_jsonb(OLD)-ARRAY['delivered_quantity','collected_quantity'])
                        OR NOT EXISTS(SELECT 1 FROM order_dispatches WHERE tenant_id=NEW.tenant_id AND id=NEW.dispatch_id AND status IN ('in_delivery','delivered')) THEN
                        RAISE EXCEPTION 'Delivery outcome is immutable' USING ERRCODE='23514'; END IF;
                    RETURN NEW;
                END; $$;
                DROP TRIGGER order_dispatch_item_immutable ON order_dispatch_items;
                CREATE TRIGGER order_dispatch_item_immutable BEFORE UPDATE OR DELETE ON order_dispatch_items FOR EACH ROW EXECUTE FUNCTION protect_delivery_outcome();
                CREATE POLICY tenant_update ON order_dispatch_items FOR UPDATE USING (tenant_id=NULLIF(current_setting('app.tenant_id',true),'')::uuid)
                    WITH CHECK(tenant_id=NULLIF(current_setting('app.tenant_id',true),'')::uuid);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN IF EXISTS(SELECT 1 FROM order_dispatches WHERE status IN ('in_delivery','delivered')) THEN
                    RAISE EXCEPTION 'Preserve delivery history before downgrade'; END IF; END $$;
                DROP POLICY tenant_update ON order_dispatch_items;
                DROP TRIGGER order_dispatch_item_immutable ON order_dispatch_items;
                DROP FUNCTION protect_delivery_outcome();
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

                CREATE OR REPLACE FUNCTION protect_order_dispatch() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'Dispatch history is immutable' USING ERRCODE = '23514'; END IF;
                    IF OLD.status <> 'assigned' OR NEW.status <> 'withdrawn' OR NEW.version <> OLD.version + 1
                        OR (to_jsonb(NEW) - ARRAY['status','version','withdrawn_at','withdrawal_reason']) IS DISTINCT FROM
                           (to_jsonb(OLD) - ARRAY['status','version','withdrawn_at','withdrawal_reason']) THEN
                        RAISE EXCEPTION 'Only withdrawal is allowed' USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END; $$;


                CREATE OR REPLACE FUNCTION validate_order_dispatch_item() RETURNS trigger LANGUAGE plpgsql AS $$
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
                CREATE TRIGGER order_dispatch_item_immutable BEFORE UPDATE OR DELETE ON order_dispatch_items
                    FOR EACH ROW EXECUTE FUNCTION reject_unit_stock_movement_mutation();
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_customer_container_debts_order_dispatches_tenant_id_unit_id~",
                table: "customer_container_debts");

            migrationBuilder.DropForeignKey(
                name: "FK_shift_cargo_movements_order_dispatches_tenant_id_unit_id_sh~",
                table: "shift_cargo_movements");

            migrationBuilder.DropIndex(
                name: "IX_shift_cargo_movements_tenant_id_dispatch_id_product_id",
                table: "shift_cargo_movements");

            migrationBuilder.DropIndex(
                name: "IX_shift_cargo_movements_tenant_id_unit_id_shift_id_dispatch_id",
                table: "shift_cargo_movements");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cargo_movement",
                table: "shift_cargo_movements");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cargo_stock_reference",
                table: "shift_cargo_movements");

            migrationBuilder.DropCheckConstraint(
                name: "ck_order_assignment",
                table: "orders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_order_state",
                table: "orders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_order_event",
                table: "order_events");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_order_dispatches_tenant_id_unit_id_id",
                table: "order_dispatches");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_order_dispatches_tenant_id_unit_id_shift_id_id",
                table: "order_dispatches");

            migrationBuilder.DropIndex(
                name: "ix_dispatches_shift_assigned",
                table: "order_dispatches");

            migrationBuilder.DropCheckConstraint(
                name: "ck_dispatch_payment",
                table: "order_dispatches");

            migrationBuilder.DropCheckConstraint(
                name: "ck_dispatch_state",
                table: "order_dispatches");

            migrationBuilder.DropCheckConstraint(
                name: "ck_dispatch_item_delivered",
                table: "order_dispatch_items");

            migrationBuilder.DropIndex(
                name: "IX_customer_container_debts_tenant_id_dispatch_id_product_id",
                table: "customer_container_debts");

            migrationBuilder.DropIndex(
                name: "IX_customer_container_debts_tenant_id_unit_id_dispatch_id",
                table: "customer_container_debts");

            migrationBuilder.DropColumn(
                name: "dispatch_id",
                table: "shift_cargo_movements");

            migrationBuilder.DropColumn(
                name: "delivered_at",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "delivered_amount",
                table: "order_dispatches");

            migrationBuilder.DropColumn(
                name: "delivered_at",
                table: "order_dispatches");

            migrationBuilder.DropColumn(
                name: "delivered_on_device_at",
                table: "order_dispatches");

            migrationBuilder.DropColumn(
                name: "paid_amount",
                table: "order_dispatches");

            migrationBuilder.DropColumn(
                name: "payment_method",
                table: "order_dispatches");

            migrationBuilder.DropColumn(
                name: "started_at",
                table: "order_dispatches");

            migrationBuilder.DropColumn(
                name: "started_on_device_at",
                table: "order_dispatches");

            migrationBuilder.DropColumn(
                name: "collected_quantity",
                table: "order_dispatch_items");

            migrationBuilder.DropColumn(
                name: "delivered_quantity",
                table: "order_dispatch_items");

            migrationBuilder.DropColumn(
                name: "dispatch_id",
                table: "customer_container_debts");

            migrationBuilder.AlterColumn<Guid>(
                name: "stock_movement_id",
                table: "shift_cargo_movements",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_shift_cargo_movements_tenant_id_unit_id_shift_id",
                table: "shift_cargo_movements",
                columns: new[] { "tenant_id", "unit_id", "shift_id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_cargo_movement",
                table: "shift_cargo_movements",
                sql: "full_after >= 0 AND empty_after >= 0 AND full_after::bigint - full_delta >= 0 AND empty_after::bigint - empty_delta >= 0 AND ((kind = 'load' AND full_delta >= 0 AND empty_delta >= 0 AND (full_delta > 0 OR empty_delta > 0)) OR (kind = 'return' AND full_delta <= 0 AND empty_delta <= 0 AND (full_delta < 0 OR empty_delta < 0)))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_cargo_stock_reference",
                table: "shift_cargo_movements",
                sql: "stock_movement_id = id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_order_assignment",
                table: "orders",
                sql: "(status = 'assigned') = (assigned_shift_id IS NOT NULL) AND (status = 'assigned') = (assigned_by_membership_id IS NOT NULL) AND (status = 'assigned') = (assigned_at IS NOT NULL) AND (status = 'assigned') = (assigned_driver_name IS NOT NULL) AND (status = 'assigned') = (assigned_vehicle_name IS NOT NULL) AND (status = 'assigned') = (assigned_vehicle_plate IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_order_state",
                table: "orders",
                sql: "status IN ('pending','assigned','cancelled') AND version > 0 AND number > 0 AND (status = 'cancelled') = (cancelled_at IS NOT NULL) AND (status = 'cancelled') = (cancellation_reason IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_order_event",
                table: "order_events",
                sql: "version > 0 AND kind IN ('created','updated','cancelled','assigned','unassigned')");

            migrationBuilder.CreateIndex(
                name: "ix_dispatches_shift_assigned",
                table: "order_dispatches",
                columns: new[] { "tenant_id", "shift_id", "assigned_at", "id" },
                filter: "status = 'assigned'");

            migrationBuilder.CreateIndex(
                name: "IX_order_dispatches_tenant_id_unit_id_shift_id",
                table: "order_dispatches",
                columns: new[] { "tenant_id", "unit_id", "shift_id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_dispatch_state",
                table: "order_dispatches",
                sql: "number > 0 AND version > 0 AND status IN ('assigned','withdrawn') AND (status = 'withdrawn') = (withdrawn_at IS NOT NULL) AND (status = 'withdrawn') = (withdrawal_reason IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_customer_container_debts_tenant_id_unit_id",
                table: "customer_container_debts",
                columns: new[] { "tenant_id", "unit_id" });
        }
    }
}
