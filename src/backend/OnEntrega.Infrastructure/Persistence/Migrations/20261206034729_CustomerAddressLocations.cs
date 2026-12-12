using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CustomerAddressLocations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "latitude",
                table: "customer_addresses",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "location_confirmed_at",
                table: "customer_addresses",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "location_provider",
                table: "customer_addresses",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "longitude",
                table: "customer_addresses",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_customer_address_location",
                table: "customer_addresses",
                sql: "(latitude IS NULL AND longitude IS NULL AND location_provider IS NULL AND location_confirmed_at IS NULL) OR (latitude IS NOT NULL AND longitude IS NOT NULL AND latitude BETWEEN -90 AND 90 AND longitude BETWEEN -180 AND 180 AND location_provider IS NOT NULL AND location_provider IN ('manual','geoapify') AND location_confirmed_at IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_customer_address_location",
                table: "customer_addresses");

            migrationBuilder.DropColumn(
                name: "latitude",
                table: "customer_addresses");

            migrationBuilder.DropColumn(
                name: "location_confirmed_at",
                table: "customer_addresses");

            migrationBuilder.DropColumn(
                name: "location_provider",
                table: "customer_addresses");

            migrationBuilder.DropColumn(
                name: "longitude",
                table: "customer_addresses");
        }
    }
}
