using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FlexibleContainerReturns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_dispatch_item_delivered",
                table: "order_dispatch_items");

            migrationBuilder.AddCheckConstraint(
                name: "ck_dispatch_item_delivered",
                table: "order_dispatch_items",
                sql: "(delivered_quantity IS NULL) = (collected_quantity IS NULL) AND (delivered_quantity IS NULL OR (delivered_quantity >= 0 AND delivered_quantity <= quantity AND collected_quantity >= 0 AND collected_quantity <= delivered_quantity AND (mode = 'exchange' OR collected_quantity = 0)))");
            migrationBuilder.Sql("""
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
                    IF allocated+NEW.quantity > source.quantity OR NEW.deferred_container_quantity > greatest(0,source.deferred_container_quantity-deferred) THEN
                        RAISE EXCEPTION 'Dispatch exceeds remaining quantity' USING ERRCODE='23514'; END IF;
                    RETURN NEW;
                END; $$;
                CREATE OR REPLACE FUNCTION protect_delivery_outcome() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP='DELETE' OR OLD.delivered_quantity IS NOT NULL OR NEW.delivered_quantity IS NULL
                        OR (to_jsonb(NEW)-ARRAY['delivered_quantity','collected_quantity']) IS DISTINCT FROM (to_jsonb(OLD)-ARRAY['delivered_quantity','collected_quantity'])
                        OR NOT EXISTS(SELECT 1 FROM order_dispatches WHERE tenant_id=NEW.tenant_id AND id=NEW.dispatch_id AND status IN ('in_delivery','delivered')) THEN
                        RAISE EXCEPTION 'Delivery outcome is immutable' USING ERRCODE='23514'; END IF;
                    IF NEW.mode='exchange' AND NEW.delivered_quantity > NEW.collected_quantity
                        AND NOT EXISTS(SELECT 1 FROM orders WHERE tenant_id=NEW.tenant_id AND id=NEW.order_id AND allow_container_return_later_snapshot) THEN
                        RAISE EXCEPTION 'Container return later is not authorized' USING ERRCODE='23514'; END IF;
                    RETURN NEW;
                END; $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN IF EXISTS(SELECT 1 FROM order_dispatch_items WHERE mode='exchange' AND delivered_quantity-collected_quantity > deferred_container_quantity) THEN
                    RAISE EXCEPTION 'Preserve actual container returns before downgrade'; END IF; END $$;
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
                CREATE OR REPLACE FUNCTION protect_delivery_outcome() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP='DELETE' OR OLD.delivered_quantity IS NOT NULL OR NEW.delivered_quantity IS NULL
                        OR (to_jsonb(NEW)-ARRAY['delivered_quantity','collected_quantity']) IS DISTINCT FROM (to_jsonb(OLD)-ARRAY['delivered_quantity','collected_quantity'])
                        OR NOT EXISTS(SELECT 1 FROM order_dispatches WHERE tenant_id=NEW.tenant_id AND id=NEW.dispatch_id AND status IN ('in_delivery','delivered')) THEN
                        RAISE EXCEPTION 'Delivery outcome is immutable' USING ERRCODE='23514'; END IF;
                    RETURN NEW;
                END; $$;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "ck_dispatch_item_delivered",
                table: "order_dispatch_items");

            migrationBuilder.AddCheckConstraint(
                name: "ck_dispatch_item_delivered",
                table: "order_dispatch_items",
                sql: "(delivered_quantity IS NULL) = (collected_quantity IS NULL) AND (delivered_quantity IS NULL OR (delivered_quantity >= 0 AND delivered_quantity <= quantity AND collected_quantity >= 0 AND collected_quantity <= delivered_quantity AND ((mode = 'exchange' AND delivered_quantity-collected_quantity <= deferred_container_quantity) OR (mode <> 'exchange' AND collected_quantity = 0))))");
        }
    }
}
