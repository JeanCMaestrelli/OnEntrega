using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DatabasePerformanceIntegrity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_orders_customer_addresses_tenant_id_customer_address_id",
                table: "orders");

            migrationBuilder.DropIndex(
                name: "IX_orders_tenant_id_customer_address_id",
                table: "orders");

            migrationBuilder.DropIndex(
                name: "IX_orders_tenant_id_customer_id",
                table: "orders");

            migrationBuilder.DropIndex(
                name: "IX_customers_tenant_id_name",
                table: "customers");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_customer_addresses_tenant_id_id",
                table: "customer_addresses");

            migrationBuilder.DropIndex(
                name: "IX_customer_addresses_tenant_id_customer_id",
                table: "customer_addresses");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_customer_addresses_tenant_id_customer_id_id",
                table: "customer_addresses",
                columns: new[] { "tenant_id", "customer_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_product_history",
                table: "unit_stock_movements",
                columns: new[] { "tenant_id", "unit_id", "product_id", "occurred_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_orders_customer_history",
                table: "orders",
                columns: new[] { "tenant_id", "customer_id", "unit_id", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_orders_tenant_id_customer_id_customer_address_id",
                table: "orders",
                columns: new[] { "tenant_id", "customer_id", "customer_address_id" });

            migrationBuilder.CreateIndex(
                name: "ix_orders_unit_status_created",
                table: "orders",
                columns: new[] { "tenant_id", "unit_id", "status", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_order_items_tenant_id_order_id_position",
                table: "order_items",
                columns: new[] { "tenant_id", "order_id", "position" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_order_event_snapshot",
                table: "order_events",
                sql: "jsonb_typeof(snapshot_json) = 'object' AND snapshot_json @> jsonb_build_object('id', order_id::text, 'version', version)");

            migrationBuilder.CreateIndex(
                name: "IX_customers_tenant_id_name_id",
                table: "customers",
                columns: new[] { "tenant_id", "name", "id" });

            migrationBuilder.CreateIndex(
                name: "ux_customer_addresses_primary",
                table: "customer_addresses",
                columns: new[] { "tenant_id", "customer_id" },
                unique: true,
                filter: "is_active AND is_primary");

            migrationBuilder.AddCheckConstraint(
                name: "ck_customer_address_primary_active",
                table: "customer_addresses",
                sql: "NOT is_primary OR is_active");

            migrationBuilder.CreateIndex(
                name: "IX_catalog_products_tenant_id_name_id",
                table: "catalog_products",
                columns: new[] { "tenant_id", "name", "id" });

            migrationBuilder.AddForeignKey(
                name: "FK_orders_customer_addresses_tenant_id_customer_id_customer_ad~",
                table: "orders",
                columns: new[] { "tenant_id", "customer_id", "customer_address_id" },
                principalTable: "customer_addresses",
                principalColumns: new[] { "tenant_id", "customer_id", "id" },
                onDelete: ReferentialAction.Restrict);

            // A branch and its customers belong to one tenant; independent estimates badly undercount these filters.
            migrationBuilder.Sql("CREATE STATISTICS st_orders_scope (dependencies, mcv) ON tenant_id, unit_id, customer_id, status FROM public.orders; ANALYZE public.orders;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP STATISTICS public.st_orders_scope;");
            migrationBuilder.DropForeignKey(
                name: "FK_orders_customer_addresses_tenant_id_customer_id_customer_ad~",
                table: "orders");

            migrationBuilder.DropIndex(
                name: "ix_stock_product_history",
                table: "unit_stock_movements");

            migrationBuilder.DropIndex(
                name: "ix_orders_customer_history",
                table: "orders");

            migrationBuilder.DropIndex(
                name: "IX_orders_tenant_id_customer_id_customer_address_id",
                table: "orders");

            migrationBuilder.DropIndex(
                name: "ix_orders_unit_status_created",
                table: "orders");

            migrationBuilder.DropIndex(
                name: "IX_order_items_tenant_id_order_id_position",
                table: "order_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_order_event_snapshot",
                table: "order_events");

            migrationBuilder.DropIndex(
                name: "IX_customers_tenant_id_name_id",
                table: "customers");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_customer_addresses_tenant_id_customer_id_id",
                table: "customer_addresses");

            migrationBuilder.DropIndex(
                name: "ux_customer_addresses_primary",
                table: "customer_addresses");

            migrationBuilder.DropCheckConstraint(
                name: "ck_customer_address_primary_active",
                table: "customer_addresses");

            migrationBuilder.DropIndex(
                name: "IX_catalog_products_tenant_id_name_id",
                table: "catalog_products");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_customer_addresses_tenant_id_id",
                table: "customer_addresses",
                columns: new[] { "tenant_id", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_orders_tenant_id_customer_address_id",
                table: "orders",
                columns: new[] { "tenant_id", "customer_address_id" });

            migrationBuilder.CreateIndex(
                name: "IX_orders_tenant_id_customer_id",
                table: "orders",
                columns: new[] { "tenant_id", "customer_id" });

            migrationBuilder.CreateIndex(
                name: "IX_customers_tenant_id_name",
                table: "customers",
                columns: new[] { "tenant_id", "name" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_addresses_tenant_id_customer_id",
                table: "customer_addresses",
                columns: new[] { "tenant_id", "customer_id" });

            migrationBuilder.AddForeignKey(
                name: "FK_orders_customer_addresses_tenant_id_customer_address_id",
                table: "orders",
                columns: new[] { "tenant_id", "customer_address_id" },
                principalTable: "customer_addresses",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);
        }
    }
}
