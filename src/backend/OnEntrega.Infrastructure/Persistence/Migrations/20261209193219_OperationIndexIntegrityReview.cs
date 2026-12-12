using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OperationIndexIntegrityReview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddCheckConstraint(
                name: "ck_order_total_finite",
                table: "orders",
                sql: "total <> 'NaN'::numeric");

            migrationBuilder.AddCheckConstraint(
                name: "ck_order_payment_amount_finite",
                table: "order_payments",
                sql: "amount <> 'NaN'::numeric");

            migrationBuilder.AddCheckConstraint(
                name: "ck_order_item_amounts_finite",
                table: "order_items",
                sql: "unit_price <> 'NaN'::numeric AND line_total <> 'NaN'::numeric");

            migrationBuilder.CreateIndex(
                name: "ix_dispatches_shift_delivered",
                table: "order_dispatches",
                columns: new[] { "tenant_id", "shift_id", "delivered_at", "id" },
                filter: "status = 'delivered'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_dispatch_amounts_finite",
                table: "order_dispatches",
                sql: "delivered_amount <> 'NaN'::numeric AND paid_amount <> 'NaN'::numeric");

            migrationBuilder.AddCheckConstraint(
                name: "ck_dispatch_item_price_finite",
                table: "order_dispatch_items",
                sql: "unit_price <> 'NaN'::numeric");

            migrationBuilder.AddCheckConstraint(
                name: "ck_catalog_prices_finite",
                table: "catalog_products",
                sql: "exchange_price IS DISTINCT FROM 'NaN'::numeric AND full_container_price IS DISTINCT FROM 'NaN'::numeric AND empty_container_price IS DISTINCT FROM 'NaN'::numeric");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_order_total_finite",
                table: "orders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_order_payment_amount_finite",
                table: "order_payments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_order_item_amounts_finite",
                table: "order_items");

            migrationBuilder.DropIndex(
                name: "ix_dispatches_shift_delivered",
                table: "order_dispatches");

            migrationBuilder.DropCheckConstraint(
                name: "ck_dispatch_amounts_finite",
                table: "order_dispatches");

            migrationBuilder.DropCheckConstraint(
                name: "ck_dispatch_item_price_finite",
                table: "order_dispatch_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_catalog_prices_finite",
                table: "catalog_products");
        }
    }
}
