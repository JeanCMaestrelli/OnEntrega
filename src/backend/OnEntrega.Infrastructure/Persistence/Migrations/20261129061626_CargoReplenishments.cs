using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CargoReplenishments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_shift_cargo_movements_operational_shifts_tenant_id_unit_id_~",
                table: "shift_cargo_movements");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cargo_movement",
                table: "shift_cargo_movements");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cargo_stock_reference",
                table: "shift_cargo_movements");

            migrationBuilder.AddColumn<Guid>(
                name: "counterpart_shift_id",
                table: "shift_cargo_movements",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "transfer_id",
                table: "shift_cargo_movements",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "shift_cargo_transfers",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_shift_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_shift_id = table.Column<Guid>(type: "uuid", nullable: false),
                    full_quantity = table.Column<int>(type: "integer", nullable: false),
                    empty_quantity = table.Column<int>(type: "integer", nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    request_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    actor_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shift_cargo_transfers", x => new { x.tenant_id, x.id });
                    table.UniqueConstraint("AK_shift_cargo_transfers_tenant_id_unit_id_product_id_id", x => new { x.tenant_id, x.unit_id, x.product_id, x.id });
                    table.CheckConstraint("ck_cargo_transfer", "from_shift_id <> to_shift_id AND full_quantity >= 0 AND empty_quantity >= 0 AND (full_quantity > 0 OR empty_quantity > 0)");
                    table.ForeignKey(
                        name: "FK_shift_cargo_transfers_catalog_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalTable: "catalog_products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_shift_cargo_transfers_operational_shifts_tenant_id_unit_id_~",
                        columns: x => new { x.tenant_id, x.unit_id, x.from_shift_id },
                        principalTable: "operational_shifts",
                        principalColumns: new[] { "tenant_id", "unit_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_shift_cargo_transfers_operational_shifts_tenant_id_unit_id~1",
                        columns: x => new { x.tenant_id, x.unit_id, x.to_shift_id },
                        principalTable: "operational_shifts",
                        principalColumns: new[] { "tenant_id", "unit_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_shift_cargo_transfers_tenant_memberships_tenant_id_actor_me~",
                        columns: x => new { x.tenant_id, x.actor_membership_id },
                        principalTable: "tenant_memberships",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_shift_cargo_movements_tenant_id_transfer_id_shift_id",
                table: "shift_cargo_movements",
                columns: new[] { "tenant_id", "transfer_id", "shift_id" },
                unique: true,
                filter: "transfer_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_shift_cargo_movements_tenant_id_unit_id_counterpart_shift_id",
                table: "shift_cargo_movements",
                columns: new[] { "tenant_id", "unit_id", "counterpart_shift_id" });

            migrationBuilder.CreateIndex(
                name: "IX_shift_cargo_movements_tenant_id_unit_id_product_id_transfer~",
                table: "shift_cargo_movements",
                columns: new[] { "tenant_id", "unit_id", "product_id", "transfer_id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_cargo_movement",
                table: "shift_cargo_movements",
                sql: "full_after >= 0 AND empty_after >= 0 AND full_after::bigint - full_delta >= 0 AND empty_after::bigint - empty_delta >= 0 AND ((kind = 'load' AND full_delta >= 0 AND empty_delta >= 0 AND (full_delta > 0 OR empty_delta > 0)) OR (kind = 'return' AND full_delta <= 0 AND empty_delta <= 0 AND (full_delta < 0 OR empty_delta < 0)) OR (kind = 'delivery' AND full_delta <= 0 AND (full_delta <> 0 OR empty_delta <> 0)) OR (kind = 'transfer' AND (full_delta <> 0 OR empty_delta <> 0)))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_cargo_stock_reference",
                table: "shift_cargo_movements",
                sql: "(kind = 'delivery' AND stock_movement_id IS NULL AND dispatch_id IS NOT NULL AND transfer_id IS NULL AND counterpart_shift_id IS NULL) OR (kind IN ('load','return') AND stock_movement_id IS NOT NULL AND stock_movement_id = id AND dispatch_id IS NULL AND transfer_id IS NULL AND counterpart_shift_id IS NULL) OR (kind = 'transfer' AND stock_movement_id IS NULL AND dispatch_id IS NULL AND transfer_id IS NOT NULL AND counterpart_shift_id IS NOT NULL AND counterpart_shift_id <> shift_id)");

            migrationBuilder.CreateIndex(
                name: "IX_shift_cargo_transfers_tenant_id_actor_membership_id",
                table: "shift_cargo_transfers",
                columns: new[] { "tenant_id", "actor_membership_id" });

            migrationBuilder.CreateIndex(
                name: "IX_shift_cargo_transfers_tenant_id_product_id",
                table: "shift_cargo_transfers",
                columns: new[] { "tenant_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "IX_shift_cargo_transfers_tenant_id_unit_id_from_shift_id",
                table: "shift_cargo_transfers",
                columns: new[] { "tenant_id", "unit_id", "from_shift_id" });

            migrationBuilder.CreateIndex(
                name: "IX_shift_cargo_transfers_tenant_id_unit_id_occurred_at_id",
                table: "shift_cargo_transfers",
                columns: new[] { "tenant_id", "unit_id", "occurred_at", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_shift_cargo_transfers_tenant_id_unit_id_to_shift_id",
                table: "shift_cargo_transfers",
                columns: new[] { "tenant_id", "unit_id", "to_shift_id" });

            migrationBuilder.AddForeignKey(
                name: "FK_shift_cargo_movements_operational_shifts_tenant_id_unit_id_~",
                table: "shift_cargo_movements",
                columns: new[] { "tenant_id", "unit_id", "counterpart_shift_id" },
                principalTable: "operational_shifts",
                principalColumns: new[] { "tenant_id", "unit_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_shift_cargo_movements_operational_shifts_tenant_id_unit_id~1",
                table: "shift_cargo_movements",
                columns: new[] { "tenant_id", "unit_id", "shift_id" },
                principalTable: "operational_shifts",
                principalColumns: new[] { "tenant_id", "unit_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_shift_cargo_movements_shift_cargo_transfers_tenant_id_unit_~",
                table: "shift_cargo_movements",
                columns: new[] { "tenant_id", "unit_id", "product_id", "transfer_id" },
                principalTable: "shift_cargo_transfers",
                principalColumns: new[] { "tenant_id", "unit_id", "product_id", "id" },
                onDelete: ReferentialAction.Restrict);
            migrationBuilder.Sql("""
                ALTER TABLE shift_cargo_transfers ENABLE ROW LEVEL SECURITY;
                ALTER TABLE shift_cargo_transfers FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_select ON shift_cargo_transfers FOR SELECT USING (tenant_id=NULLIF(current_setting('app.tenant_id',true),'')::uuid);
                CREATE POLICY tenant_insert ON shift_cargo_transfers FOR INSERT WITH CHECK (tenant_id=NULLIF(current_setting('app.tenant_id',true),'')::uuid);
                CREATE TRIGGER cargo_transfer_immutable BEFORE UPDATE OR DELETE ON shift_cargo_transfers
                    FOR EACH ROW EXECUTE FUNCTION reject_unit_stock_movement_mutation();
                CREATE FUNCTION validate_cargo_transfer_pair() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE transfer uuid; source shift_cargo_transfers%ROWTYPE;
                BEGIN
                    IF TG_TABLE_NAME='shift_cargo_transfers' THEN transfer:=NEW.id; ELSE transfer:=NEW.transfer_id; END IF;
                    IF transfer IS NULL THEN RETURN NULL; END IF;
                    SELECT * INTO source FROM shift_cargo_transfers WHERE tenant_id=NEW.tenant_id AND id=transfer;
                    IF NOT FOUND OR (SELECT count(*) FROM shift_cargo_movements WHERE tenant_id=source.tenant_id AND transfer_id=transfer)<>2
                        OR NOT EXISTS(SELECT 1 FROM shift_cargo_movements WHERE tenant_id=source.tenant_id AND transfer_id=transfer
                            AND shift_id=source.from_shift_id AND counterpart_shift_id=source.to_shift_id
                            AND unit_id=source.unit_id AND product_id=source.product_id AND kind='transfer'
                            AND full_delta=-source.full_quantity AND empty_delta=source.empty_quantity)
                        OR NOT EXISTS(SELECT 1 FROM shift_cargo_movements WHERE tenant_id=source.tenant_id AND transfer_id=transfer
                            AND shift_id=source.to_shift_id AND counterpart_shift_id=source.from_shift_id
                            AND unit_id=source.unit_id AND product_id=source.product_id AND kind='transfer'
                            AND full_delta=source.full_quantity AND empty_delta=-source.empty_quantity) THEN
                        RAISE EXCEPTION 'Cargo transfer must conserve both sides' USING ERRCODE='23514';
                    END IF;
                    RETURN NULL;
                END; $$;
                CREATE CONSTRAINT TRIGGER cargo_transfer_pair AFTER INSERT ON shift_cargo_transfers
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION validate_cargo_transfer_pair();
                CREATE CONSTRAINT TRIGGER cargo_movement_pair AFTER INSERT ON shift_cargo_movements
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION validate_cargo_transfer_pair();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN IF EXISTS(SELECT 1 FROM shift_cargo_transfers) THEN
                    RAISE EXCEPTION 'Cargo transfer history must be preserved'; END IF; END; $$;
                DROP TRIGGER cargo_transfer_pair ON shift_cargo_transfers;
                DROP TRIGGER cargo_movement_pair ON shift_cargo_movements;
                DROP FUNCTION validate_cargo_transfer_pair();
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_shift_cargo_movements_operational_shifts_tenant_id_unit_id_~",
                table: "shift_cargo_movements");

            migrationBuilder.DropForeignKey(
                name: "FK_shift_cargo_movements_operational_shifts_tenant_id_unit_id~1",
                table: "shift_cargo_movements");

            migrationBuilder.DropForeignKey(
                name: "FK_shift_cargo_movements_shift_cargo_transfers_tenant_id_unit_~",
                table: "shift_cargo_movements");

            migrationBuilder.DropTable(
                name: "shift_cargo_transfers");

            migrationBuilder.DropIndex(
                name: "IX_shift_cargo_movements_tenant_id_transfer_id_shift_id",
                table: "shift_cargo_movements");

            migrationBuilder.DropIndex(
                name: "IX_shift_cargo_movements_tenant_id_unit_id_counterpart_shift_id",
                table: "shift_cargo_movements");

            migrationBuilder.DropIndex(
                name: "IX_shift_cargo_movements_tenant_id_unit_id_product_id_transfer~",
                table: "shift_cargo_movements");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cargo_movement",
                table: "shift_cargo_movements");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cargo_stock_reference",
                table: "shift_cargo_movements");

            migrationBuilder.DropColumn(
                name: "counterpart_shift_id",
                table: "shift_cargo_movements");

            migrationBuilder.DropColumn(
                name: "transfer_id",
                table: "shift_cargo_movements");

            migrationBuilder.AddCheckConstraint(
                name: "ck_cargo_movement",
                table: "shift_cargo_movements",
                sql: "full_after >= 0 AND empty_after >= 0 AND full_after::bigint - full_delta >= 0 AND empty_after::bigint - empty_delta >= 0 AND ((kind = 'load' AND full_delta >= 0 AND empty_delta >= 0 AND (full_delta > 0 OR empty_delta > 0)) OR (kind = 'return' AND full_delta <= 0 AND empty_delta <= 0 AND (full_delta < 0 OR empty_delta < 0)) OR (kind = 'delivery' AND full_delta <= 0 AND (full_delta <> 0 OR empty_delta <> 0)))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_cargo_stock_reference",
                table: "shift_cargo_movements",
                sql: "(kind = 'delivery' AND stock_movement_id IS NULL AND dispatch_id IS NOT NULL) OR (kind <> 'delivery' AND stock_movement_id IS NOT NULL AND stock_movement_id = id AND dispatch_id IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_shift_cargo_movements_operational_shifts_tenant_id_unit_id_~",
                table: "shift_cargo_movements",
                columns: new[] { "tenant_id", "unit_id", "shift_id" },
                principalTable: "operational_shifts",
                principalColumns: new[] { "tenant_id", "unit_id", "id" },
                onDelete: ReferentialAction.Restrict);
        }
    }
}
