using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations;

public partial class UnifiedProductSales : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Keep every original row and its relationships for review instead of inferring full/empty pairs by name.
        migrationBuilder.Sql("""
            ALTER TABLE products RENAME TO legacy_products;
            ALTER TABLE stock_items RENAME TO legacy_stock_items;
            CREATE TABLE catalog_products (
                id uuid NOT NULL CONSTRAINT "PK_catalog_products" PRIMARY KEY,
                tenant_id uuid NOT NULL,
                code character varying(40) NOT NULL,
                name character varying(160) NOT NULL,
                exchange_price numeric(12,2),
                full_container_price numeric(12,2),
                empty_container_price numeric(12,2),
                is_active boolean NOT NULL,
                version bigint NOT NULL,
                CONSTRAINT "AK_catalog_products_tenant_id_id" UNIQUE (tenant_id,id),
                CONSTRAINT "FK_catalog_products_tenants_tenant_id" FOREIGN KEY (tenant_id) REFERENCES tenants(id) ON DELETE RESTRICT,
                CONSTRAINT ck_catalog_products_code CHECK (code ~ '^[A-Z0-9][A-Z0-9._-]{0,39}$'),
                CONSTRAINT ck_catalog_products_prices CHECK ((exchange_price IS NULL OR exchange_price > 0) AND (full_container_price IS NULL OR full_container_price > 0) AND (empty_container_price IS NULL OR empty_container_price > 0)),
                CONSTRAINT ck_catalog_products_active_modes CHECK (NOT is_active OR exchange_price IS NOT NULL OR full_container_price IS NOT NULL OR empty_container_price IS NOT NULL)
            );
            CREATE UNIQUE INDEX "IX_catalog_products_tenant_id_code" ON catalog_products(tenant_id,code);
            ALTER TABLE legacy_products NO FORCE ROW LEVEL SECURITY;
            ALTER TABLE legacy_stock_items NO FORCE ROW LEVEL SECURITY;
            INSERT INTO catalog_products (id,tenant_id,code,name,exchange_price,full_container_price,empty_container_price,is_active,version)
                SELECT p.id,p.tenant_id,p.code,p.name,
                    CASE WHEN p.empty_stock_item_id IS NOT NULL THEN p.base_price END,
                    CASE WHEN p.empty_stock_item_id IS NULL THEN p.base_price END,
                    NULL,p.is_active AND i.is_active AND (e.id IS NULL OR e.is_active),p.version
                FROM legacy_products p
                JOIN legacy_stock_items i ON i.tenant_id=p.tenant_id AND i.id=p.stock_item_id
                LEFT JOIN legacy_stock_items e ON e.tenant_id=p.tenant_id AND e.id=p.empty_stock_item_id;
            INSERT INTO catalog_products (id,tenant_id,code,name,exchange_price,full_container_price,empty_container_price,is_active,version)
                SELECT i.id,i.tenant_id,i.code,i.name,NULL,NULL,NULL,false,i.version
                FROM legacy_stock_items i
                WHERE i.kind IN ('full','other')
                  AND NOT EXISTS (SELECT 1 FROM legacy_products p WHERE p.tenant_id=i.tenant_id AND p.stock_item_id=i.id)
                  AND NOT EXISTS (SELECT 1 FROM catalog_products p WHERE p.tenant_id=i.tenant_id AND p.code=i.code);
            ALTER TABLE legacy_products FORCE ROW LEVEL SECURITY;
            ALTER TABLE legacy_stock_items FORCE ROW LEVEL SECURITY;
            ALTER TABLE catalog_products ENABLE ROW LEVEL SECURITY;
            ALTER TABLE catalog_products FORCE ROW LEVEL SECURITY;
            CREATE POLICY tenant_select ON catalog_products FOR SELECT USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
            CREATE POLICY tenant_insert ON catalog_products FOR INSERT WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
            CREATE POLICY tenant_update ON catalog_products FOR UPDATE USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
            CREATE POLICY tenant_delete ON catalog_products FOR DELETE USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("A reversão requer reconciliação das modalidades novas com os dados preservados em legacy_products e legacy_stock_items. Restaure um backup ou crie uma migration de reconciliação.");
}
