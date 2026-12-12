using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UnitLocations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "latitude",
                table: "units",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "location_confirmed_at",
                table: "units",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "location_provider",
                table: "units",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "longitude",
                table: "units",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_unit_location",
                table: "units",
                sql: "(latitude IS NULL AND longitude IS NULL AND location_provider IS NULL AND location_confirmed_at IS NULL) OR (latitude IS NOT NULL AND longitude IS NOT NULL AND latitude BETWEEN -90 AND 90 AND longitude BETWEEN -180 AND 180 AND location_provider IS NOT NULL AND location_provider IN ('manual','geoapify') AND location_confirmed_at IS NOT NULL AND postal_code IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_unit_location",
                table: "units");

            migrationBuilder.DropColumn(
                name: "latitude",
                table: "units");

            migrationBuilder.DropColumn(
                name: "location_confirmed_at",
                table: "units");

            migrationBuilder.DropColumn(
                name: "location_provider",
                table: "units");

            migrationBuilder.DropColumn(
                name: "longitude",
                table: "units");
        }
    }
}
