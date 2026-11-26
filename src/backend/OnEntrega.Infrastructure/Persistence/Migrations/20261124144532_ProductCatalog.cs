using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ProductCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "stock_items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    unit_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stock_items", x => x.id);
                    table.UniqueConstraint("AK_stock_items_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_stock_items_code", "code ~ '^[A-Z0-9][A-Z0-9._-]{0,39}$'");
                    table.CheckConstraint("ck_stock_items_kind", "kind IN ('full','empty','other')");
                    table.CheckConstraint("ck_stock_items_unit", "unit_code = 'UN'");
                    table.ForeignKey(
                        name: "FK_stock_items_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "products",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    stock_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    empty_stock_item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    base_price = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_products", x => x.id);
                    table.UniqueConstraint("AK_products_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_products_code", "code ~ '^[A-Z0-9][A-Z0-9._-]{0,39}$'");
                    table.CheckConstraint("ck_products_price", "base_price > 0");
                    table.ForeignKey(
                        name: "FK_products_stock_items_tenant_id_empty_stock_item_id",
                        columns: x => new { x.tenant_id, x.empty_stock_item_id },
                        principalTable: "stock_items",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_products_stock_items_tenant_id_stock_item_id",
                        columns: x => new { x.tenant_id, x.stock_item_id },
                        principalTable: "stock_items",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_products_tenant_id_code",
                table: "products",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_products_tenant_id_empty_stock_item_id",
                table: "products",
                columns: new[] { "tenant_id", "empty_stock_item_id" });

            migrationBuilder.CreateIndex(
                name: "IX_products_tenant_id_stock_item_id",
                table: "products",
                columns: new[] { "tenant_id", "stock_item_id" });

            migrationBuilder.CreateIndex(
                name: "IX_stock_items_tenant_id_code",
                table: "stock_items",
                columns: new[] { "tenant_id", "code" },
                unique: true);
            foreach (var table in new[] { "stock_items", "products" })
            {
                migrationBuilder.Sql($"""
                    ALTER TABLE {table} ENABLE ROW LEVEL SECURITY;
                    ALTER TABLE {table} FORCE ROW LEVEL SECURITY;
                    CREATE POLICY tenant_select ON {table} FOR SELECT USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                    CREATE POLICY tenant_insert ON {table} FOR INSERT WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                    CREATE POLICY tenant_update ON {table} FOR UPDATE USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                    CREATE POLICY tenant_delete ON {table} FOR DELETE USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                    """);
            }
            migrationBuilder.Sql("""
                ALTER TABLE tenant_roles NO FORCE ROW LEVEL SECURITY;
                ALTER TABLE role_permissions NO FORCE ROW LEVEL SECURITY;
                INSERT INTO role_permissions (tenant_id, role_id, permission)
                    SELECT tenant_id, id, 'catalog.read' FROM tenant_roles WHERE name IN ('Administrador','Atendente')
                    ON CONFLICT DO NOTHING;
                INSERT INTO role_permissions (tenant_id, role_id, permission)
                    SELECT tenant_id, id, 'catalog.manage' FROM tenant_roles WHERE name = 'Administrador'
                    ON CONFLICT DO NOTHING;
                ALTER TABLE tenant_roles FORCE ROW LEVEL SECURITY;
                ALTER TABLE role_permissions FORCE ROW LEVEL SECURITY;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE role_permissions NO FORCE ROW LEVEL SECURITY;
                DELETE FROM role_permissions WHERE permission IN ('catalog.read','catalog.manage');
                ALTER TABLE role_permissions FORCE ROW LEVEL SECURITY;
                """);
            migrationBuilder.DropTable(
                name: "products");

            migrationBuilder.DropTable(
                name: "stock_items");
        }
    }
}
