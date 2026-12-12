using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DriverContainerCollections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Selling an empty and collecting an old debt can produce a valid zero net cargo delta.
            migrationBuilder.DropCheckConstraint(name: "ck_cargo_movement", table: "shift_cargo_movements");
            migrationBuilder.AddCheckConstraint(name: "ck_cargo_movement", table: "shift_cargo_movements",
                sql: "full_after >= 0 AND empty_after >= 0 AND full_after::bigint - full_delta >= 0 AND empty_after::bigint - empty_delta >= 0 AND ((kind = 'load' AND full_delta >= 0 AND empty_delta >= 0 AND (full_delta > 0 OR empty_delta > 0)) OR (kind = 'return' AND full_delta <= 0 AND empty_delta <= 0 AND (full_delta < 0 OR empty_delta < 0)) OR (kind = 'delivery' AND full_delta <= 0) OR (kind = 'transfer' AND (full_delta <> 0 OR empty_delta <> 0)))");
            migrationBuilder.DropCheckConstraint(
                name: "ck_container_entry_kind",
                table: "customer_container_entries");

            migrationBuilder.AddColumn<Guid>(
                name: "shift_cargo_movement_id",
                table: "customer_container_entries",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_customer_container_entries_tenant_id_shift_cargo_movement_id",
                table: "customer_container_entries",
                columns: new[] { "tenant_id", "shift_cargo_movement_id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_container_entry_kind",
                table: "customer_container_entries",
                sql: "quantity > 0 AND pending_after >= 0 AND ((kind = 'pending' AND pending_after = quantity AND stock_movement_id IS NULL AND shift_cargo_movement_id IS NULL) OR (kind = 'return' AND ((stock_movement_id IS NOT NULL AND shift_cargo_movement_id IS NULL) OR (stock_movement_id IS NULL AND shift_cargo_movement_id IS NOT NULL))))");

            migrationBuilder.AddForeignKey(
                name: "FK_customer_container_entries_shift_cargo_movements_tenant_id_~",
                table: "customer_container_entries",
                columns: new[] { "tenant_id", "shift_cargo_movement_id" },
                principalTable: "shift_cargo_movements",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(name: "ck_cargo_movement", table: "shift_cargo_movements");
            migrationBuilder.AddCheckConstraint(name: "ck_cargo_movement", table: "shift_cargo_movements",
                sql: "full_after >= 0 AND empty_after >= 0 AND full_after::bigint - full_delta >= 0 AND empty_after::bigint - empty_delta >= 0 AND ((kind = 'load' AND full_delta >= 0 AND empty_delta >= 0 AND (full_delta > 0 OR empty_delta > 0)) OR (kind = 'return' AND full_delta <= 0 AND empty_delta <= 0 AND (full_delta < 0 OR empty_delta < 0)) OR (kind = 'delivery' AND full_delta <= 0 AND (full_delta <> 0 OR empty_delta <> 0)) OR (kind = 'transfer' AND (full_delta <> 0 OR empty_delta <> 0)))");
            migrationBuilder.DropForeignKey(
                name: "FK_customer_container_entries_shift_cargo_movements_tenant_id_~",
                table: "customer_container_entries");

            migrationBuilder.DropIndex(
                name: "IX_customer_container_entries_tenant_id_shift_cargo_movement_id",
                table: "customer_container_entries");

            migrationBuilder.DropCheckConstraint(
                name: "ck_container_entry_kind",
                table: "customer_container_entries");

            migrationBuilder.DropColumn(
                name: "shift_cargo_movement_id",
                table: "customer_container_entries");

            migrationBuilder.AddCheckConstraint(
                name: "ck_container_entry_kind",
                table: "customer_container_entries",
                sql: "quantity > 0 AND pending_after >= 0 AND ((kind = 'pending' AND pending_after = quantity AND stock_movement_id IS NULL) OR (kind = 'return' AND stock_movement_id IS NOT NULL))");
        }
    }
}
