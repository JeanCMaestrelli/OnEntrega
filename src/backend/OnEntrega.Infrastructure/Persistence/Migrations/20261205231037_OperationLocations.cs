using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OperationLocations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint("ck_order_event", "order_events");
            migrationBuilder.AddCheckConstraint("ck_order_event", "order_events", "version > 0 AND kind IN ('created','updated','cancelled','assigned','unassigned','started','delivered','located')");
            migrationBuilder.Sql(HistoryGuard("'destination_latitude','destination_longitude','destination_provider','destination_confirmed_at','destination_version',"));
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "destination_confirmed_at",
                table: "orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "destination_latitude",
                table: "orders",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "destination_longitude",
                table: "orders",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "destination_provider",
                table: "orders",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "destination_version",
                table: "orders",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<double>(
                name: "latitude",
                table: "operational_shifts",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "location_accuracy",
                table: "operational_shifts",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "location_captured_at",
                table: "operational_shifts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "location_is_mocked",
                table: "operational_shifts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "location_received_at",
                table: "operational_shifts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "longitude",
                table: "operational_shifts",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_order_destination",
                table: "orders",
                sql: "destination_version >= 0 AND ((destination_latitude IS NULL AND destination_longitude IS NULL AND destination_provider IS NULL AND destination_confirmed_at IS NULL) OR (destination_latitude IS NOT NULL AND destination_longitude IS NOT NULL AND destination_latitude BETWEEN -90 AND 90 AND destination_longitude BETWEEN -180 AND 180 AND destination_provider IN ('manual','geoapify') AND destination_provider IS NOT NULL AND destination_confirmed_at IS NOT NULL))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_shift_location",
                table: "operational_shifts",
                sql: "(latitude IS NULL AND longitude IS NULL AND location_accuracy IS NULL AND location_captured_at IS NULL AND location_received_at IS NULL) OR (latitude BETWEEN -90 AND 90 AND longitude BETWEEN -180 AND 180 AND location_accuracy BETWEEN 0 AND 1000 AND latitude IS NOT NULL AND longitude IS NOT NULL AND location_accuracy IS NOT NULL AND location_captured_at IS NOT NULL AND location_received_at IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(HistoryGuard(""));
            migrationBuilder.DropCheckConstraint("ck_order_event", "order_events");
            migrationBuilder.AddCheckConstraint("ck_order_event", "order_events", "version > 0 AND kind IN ('created','updated','cancelled','assigned','unassigned','started','delivered')");
            migrationBuilder.DropCheckConstraint(
                name: "ck_order_destination",
                table: "orders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_shift_location",
                table: "operational_shifts");

            migrationBuilder.DropColumn(
                name: "destination_confirmed_at",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "destination_latitude",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "destination_longitude",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "destination_provider",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "destination_version",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "latitude",
                table: "operational_shifts");

            migrationBuilder.DropColumn(
                name: "location_accuracy",
                table: "operational_shifts");

            migrationBuilder.DropColumn(
                name: "location_captured_at",
                table: "operational_shifts");

            migrationBuilder.DropColumn(
                name: "location_is_mocked",
                table: "operational_shifts");

            migrationBuilder.DropColumn(
                name: "location_received_at",
                table: "operational_shifts");

            migrationBuilder.DropColumn(
                name: "longitude",
                table: "operational_shifts");
        }

        // Preserve all existing commercial/history protections while allowing an audited destination correction.
        private static string HistoryGuard(string locationColumns) => $$"""
            CREATE OR REPLACE FUNCTION protect_order_history() RETURNS trigger LANGUAGE plpgsql AS $$
            DECLARE mutable text[] := ARRAY[{{locationColumns}}'status','version','updated_at','delivered_at','assigned_shift_id','assigned_by_membership_id','assigned_at','assigned_driver_name','assigned_vehicle_name','assigned_vehicle_plate'];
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
            """;
    }
}
