using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StandardProducts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_order_item",
                table: "order_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_dispatch_item_quantity",
                table: "order_dispatch_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_catalog_prices_finite",
                table: "catalog_products");

            migrationBuilder.DropCheckConstraint(
                name: "ck_catalog_products_active_modes",
                table: "catalog_products");

            migrationBuilder.DropCheckConstraint(
                name: "ck_catalog_products_prices",
                table: "catalog_products");

            migrationBuilder.AddColumn<string>(
                name: "kind",
                table: "catalog_products",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "container");

            migrationBuilder.AddColumn<decimal>(
                name: "unit_price",
                table: "catalog_products",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_order_item",
                table: "order_items",
                sql: "quantity > 0 AND position >= 0 AND product_version > 0 AND unit_price > 0 AND line_total = quantity * unit_price AND deferred_container_quantity >= 0 AND deferred_container_quantity <= quantity AND mode IN ('exchange','full_container','empty_container','unit') AND (mode = 'exchange' OR deferred_container_quantity = 0)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_dispatch_item_quantity",
                table: "order_dispatch_items",
                sql: "quantity > 0 AND position >= 0 AND product_version > 0 AND unit_price > 0 AND mode IN ('exchange','full_container','empty_container','unit') AND deferred_container_quantity >= 0 AND deferred_container_quantity <= quantity AND (mode = 'exchange' OR deferred_container_quantity = 0)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_catalog_prices_finite",
                table: "catalog_products",
                sql: "exchange_price IS DISTINCT FROM 'NaN'::numeric AND full_container_price IS DISTINCT FROM 'NaN'::numeric AND empty_container_price IS DISTINCT FROM 'NaN'::numeric AND unit_price IS DISTINCT FROM 'NaN'::numeric");

            migrationBuilder.AddCheckConstraint(
                name: "ck_catalog_product_kind",
                table: "catalog_products",
                sql: "(kind = 'standard' AND exchange_price IS NULL AND full_container_price IS NULL AND empty_container_price IS NULL) OR (kind = 'container' AND unit_price IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_catalog_products_active_modes",
                table: "catalog_products",
                sql: "NOT is_active OR exchange_price IS NOT NULL OR full_container_price IS NOT NULL OR empty_container_price IS NOT NULL OR unit_price IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_catalog_products_prices",
                table: "catalog_products",
                sql: "(exchange_price IS NULL OR exchange_price > 0) AND (full_container_price IS NULL OR full_container_price > 0) AND (empty_container_price IS NULL OR empty_container_price > 0) AND (unit_price IS NULL OR unit_price > 0)");
            migrationBuilder.Sql("""
                CREATE FUNCTION public.enforce_product_kind() RETURNS trigger
                LANGUAGE plpgsql SET search_path = pg_catalog, public AS $$
                DECLARE product_kind text;
                BEGIN
                    IF TG_TABLE_NAME = 'catalog_products' THEN
                        IF NEW.kind IS DISTINCT FROM OLD.kind THEN
                            RAISE EXCEPTION 'O tipo do produto não pode ser alterado.' USING ERRCODE = '23514', CONSTRAINT = 'ck_product_kind_immutable';
                        END IF;
                        RETURN NEW;
                    END IF;
                    SELECT kind INTO product_kind FROM public.catalog_products WHERE tenant_id = NEW.tenant_id AND id = NEW.product_id;
                    IF TG_TABLE_NAME IN ('order_items', 'order_dispatch_items') THEN
                        IF (product_kind = 'standard') IS DISTINCT FROM (NEW.mode = 'unit') AND product_kind IS NOT NULL THEN
                            RAISE EXCEPTION 'Modalidade incompatível com o tipo do produto.' USING ERRCODE = '23514', CONSTRAINT = 'ck_product_sale_kind';
                        END IF;
                    ELSIF product_kind = 'standard' THEN
                        IF TG_TABLE_NAME = 'customer_container_debts' THEN
                            RAISE EXCEPTION 'Produtos comuns não geram pendências de recipiente.' USING ERRCODE = '23514', CONSTRAINT = 'ck_standard_no_containers';
                        ELSIF TG_TABLE_NAME IN ('unit_stock_movements', 'shift_cargo_movements') THEN
                            IF NEW.empty_delta <> 0 OR NEW.empty_after <> 0 THEN
                                RAISE EXCEPTION 'Produtos comuns não possuem vazios.' USING ERRCODE = '23514', CONSTRAINT = 'ck_standard_no_containers';
                            END IF;
                        ELSIF NEW.empty_quantity <> 0 THEN
                            RAISE EXCEPTION 'Produtos comuns não possuem vazios.' USING ERRCODE = '23514', CONSTRAINT = 'ck_standard_no_containers';
                        END IF;
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER product_kind_immutable BEFORE UPDATE OF kind ON catalog_products FOR EACH ROW EXECUTE FUNCTION public.enforce_product_kind();
                """);
            foreach (var table in new[] { "unit_stock_balances", "unit_stock_movements", "shift_cargo_balances", "shift_cargo_movements", "shift_cargo_transfers", "order_items", "order_dispatch_items", "customer_container_debts" })
                migrationBuilder.Sql($"CREATE TRIGGER product_kind_rules BEFORE INSERT OR UPDATE ON {table} FOR EACH ROW EXECUTE FUNCTION public.enforce_product_kind();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Never reinterpret ordinary goods as returnable containers during rollback.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM catalog_products WHERE kind = 'standard') THEN
                        RAISE EXCEPTION 'Existem produtos comuns. A reversão exige migração explícita dos dados.';
                    END IF;
                END $$;
                DROP FUNCTION public.enforce_product_kind() CASCADE;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "ck_order_item",
                table: "order_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_dispatch_item_quantity",
                table: "order_dispatch_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_catalog_prices_finite",
                table: "catalog_products");

            migrationBuilder.DropCheckConstraint(
                name: "ck_catalog_product_kind",
                table: "catalog_products");

            migrationBuilder.DropCheckConstraint(
                name: "ck_catalog_products_active_modes",
                table: "catalog_products");

            migrationBuilder.DropCheckConstraint(
                name: "ck_catalog_products_prices",
                table: "catalog_products");

            migrationBuilder.DropColumn(
                name: "kind",
                table: "catalog_products");

            migrationBuilder.DropColumn(
                name: "unit_price",
                table: "catalog_products");

            migrationBuilder.AddCheckConstraint(
                name: "ck_order_item",
                table: "order_items",
                sql: "quantity > 0 AND position >= 0 AND product_version > 0 AND unit_price > 0 AND line_total = quantity * unit_price AND deferred_container_quantity >= 0 AND deferred_container_quantity <= quantity AND mode IN ('exchange','full_container','empty_container') AND (mode = 'exchange' OR deferred_container_quantity = 0)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_dispatch_item_quantity",
                table: "order_dispatch_items",
                sql: "quantity > 0 AND position >= 0 AND product_version > 0 AND unit_price > 0 AND mode IN ('exchange','full_container','empty_container') AND deferred_container_quantity >= 0 AND deferred_container_quantity <= quantity AND (mode = 'exchange' OR deferred_container_quantity = 0)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_catalog_prices_finite",
                table: "catalog_products",
                sql: "exchange_price IS DISTINCT FROM 'NaN'::numeric AND full_container_price IS DISTINCT FROM 'NaN'::numeric AND empty_container_price IS DISTINCT FROM 'NaN'::numeric");

            migrationBuilder.AddCheckConstraint(
                name: "ck_catalog_products_active_modes",
                table: "catalog_products",
                sql: "NOT is_active OR exchange_price IS NOT NULL OR full_container_price IS NOT NULL OR empty_container_price IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_catalog_products_prices",
                table: "catalog_products",
                sql: "(exchange_price IS NULL OR exchange_price > 0) AND (full_container_price IS NULL OR full_container_price > 0) AND (empty_container_price IS NULL OR empty_container_price > 0)");
        }
    }
}
