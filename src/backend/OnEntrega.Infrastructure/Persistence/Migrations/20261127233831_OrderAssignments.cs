using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OrderAssignments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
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
                    IF OLD.status = 'assigned' AND (NEW.status <> 'pending'
                        OR (to_jsonb(NEW) - mutable_assignment) IS DISTINCT FROM (to_jsonb(OLD) - mutable_assignment)) THEN
                        RAISE EXCEPTION 'Assigned orders must be unassigned before editing' USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END;
                $$;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "ck_order_state",
                table: "orders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_order_event",
                table: "order_events");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "assigned_at",
                table: "orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "assigned_by_membership_id",
                table: "orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "assigned_driver_name",
                table: "orders",
                type: "character varying(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "assigned_shift_id",
                table: "orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "assigned_vehicle_name",
                table: "orders",
                type: "character varying(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "assigned_vehicle_plate",
                table: "orders",
                type: "character varying(7)",
                maxLength: 7,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "reason",
                table: "order_events",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_orders_assigned_shift",
                table: "orders",
                columns: new[] { "tenant_id", "assigned_shift_id", "assigned_at", "id" },
                filter: "status = 'assigned'");

            migrationBuilder.CreateIndex(
                name: "IX_orders_tenant_id_assigned_by_membership_id",
                table: "orders",
                columns: new[] { "tenant_id", "assigned_by_membership_id" });

            migrationBuilder.CreateIndex(
                name: "IX_orders_tenant_id_unit_id_assigned_shift_id",
                table: "orders",
                columns: new[] { "tenant_id", "unit_id", "assigned_shift_id" });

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

            migrationBuilder.AddForeignKey(
                name: "FK_orders_operational_shifts_tenant_id_unit_id_assigned_shift_~",
                table: "orders",
                columns: new[] { "tenant_id", "unit_id", "assigned_shift_id" },
                principalTable: "operational_shifts",
                principalColumns: new[] { "tenant_id", "unit_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_orders_tenant_memberships_tenant_id_assigned_by_membership_~",
                table: "orders",
                columns: new[] { "tenant_id", "assigned_by_membership_id" },
                principalTable: "tenant_memberships",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION protect_order_history() RETURNS trigger LANGUAGE plpgsql AS $$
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
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_orders_operational_shifts_tenant_id_unit_id_assigned_shift_~",
                table: "orders");

            migrationBuilder.DropForeignKey(
                name: "FK_orders_tenant_memberships_tenant_id_assigned_by_membership_~",
                table: "orders");

            migrationBuilder.DropIndex(
                name: "ix_orders_assigned_shift",
                table: "orders");

            migrationBuilder.DropIndex(
                name: "IX_orders_tenant_id_assigned_by_membership_id",
                table: "orders");

            migrationBuilder.DropIndex(
                name: "IX_orders_tenant_id_unit_id_assigned_shift_id",
                table: "orders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_order_assignment",
                table: "orders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_order_state",
                table: "orders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_order_event",
                table: "order_events");

            migrationBuilder.DropColumn(
                name: "assigned_at",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "assigned_by_membership_id",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "assigned_driver_name",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "assigned_shift_id",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "assigned_vehicle_name",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "assigned_vehicle_plate",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "reason",
                table: "order_events");

            migrationBuilder.AddCheckConstraint(
                name: "ck_order_state",
                table: "orders",
                sql: "status IN ('pending','cancelled') AND version > 0 AND number > 0 AND (status = 'cancelled') = (cancelled_at IS NOT NULL) AND (status = 'cancelled') = (cancellation_reason IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_order_event",
                table: "order_events",
                sql: "version > 0 AND kind IN ('created','updated','cancelled')");
        }
    }
}
