using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnEntrega.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CustomerPaymentReceipts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "order_payments",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    request_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    actor_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_order_payments", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_order_payment_receipt", "amount > 0 AND method IN ('cash','card','pix') AND length(btrim(notes)) >= 3");
                    table.ForeignKey(
                        name: "FK_order_payments_orders_tenant_id_unit_id_order_id",
                        columns: x => new { x.tenant_id, x.unit_id, x.order_id },
                        principalTable: "orders",
                        principalColumns: new[] { "tenant_id", "unit_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_order_payments_tenant_memberships_tenant_id_actor_membershi~",
                        columns: x => new { x.tenant_id, x.actor_membership_id },
                        principalTable: "tenant_memberships",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_order_payments_tenant_id_actor_membership_id",
                table: "order_payments",
                columns: new[] { "tenant_id", "actor_membership_id" });

            migrationBuilder.CreateIndex(
                name: "IX_order_payments_tenant_id_order_id_received_at_id",
                table: "order_payments",
                columns: new[] { "tenant_id", "order_id", "received_at", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_order_payments_tenant_id_unit_id_order_id",
                table: "order_payments",
                columns: new[] { "tenant_id", "unit_id", "order_id" });

            migrationBuilder.CreateIndex(
                name: "IX_order_payments_tenant_id_unit_id_received_at_id",
                table: "order_payments",
                columns: new[] { "tenant_id", "unit_id", "received_at", "id" });
            migrationBuilder.Sql("""
                ALTER TABLE order_payments ENABLE ROW LEVEL SECURITY;
                ALTER TABLE order_payments FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_select ON order_payments FOR SELECT USING (tenant_id = NULLIF(current_setting('app.tenant_id',true),'')::uuid);
                CREATE POLICY tenant_insert ON order_payments FOR INSERT WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id',true),'')::uuid);
                CREATE FUNCTION protect_order_payment() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE pending numeric;
                BEGIN
                    IF TG_OP <> 'INSERT' THEN
                        RAISE EXCEPTION 'Payment receipts are immutable' USING ERRCODE='23514';
                    END IF;
                    PERFORM 1 FROM orders WHERE tenant_id=NEW.tenant_id AND unit_id=NEW.unit_id AND id=NEW.order_id FOR UPDATE;
                    IF NOT FOUND THEN RAISE EXCEPTION 'Order not accessible' USING ERRCODE='23503'; END IF;
                    SELECT COALESCE(SUM(delivered_amount-paid_amount),0) INTO pending
                        FROM order_dispatches WHERE tenant_id=NEW.tenant_id AND order_id=NEW.order_id;
                    SELECT pending-COALESCE(SUM(amount),0) INTO pending
                        FROM order_payments WHERE tenant_id=NEW.tenant_id AND order_id=NEW.order_id;
                    IF NEW.amount > pending THEN
                        RAISE EXCEPTION 'Payment exceeds outstanding delivered value' USING ERRCODE='23514';
                    END IF;
                    RETURN NEW;
                END; $$;
                CREATE TRIGGER order_payment_guard BEFORE INSERT OR UPDATE OR DELETE ON order_payments FOR EACH ROW EXECUTE FUNCTION protect_order_payment();
                ALTER TABLE tenant_roles NO FORCE ROW LEVEL SECURITY;
                ALTER TABLE role_permissions NO FORCE ROW LEVEL SECURITY;
                INSERT INTO role_permissions (tenant_id,role_id,permission)
                    SELECT tenant_id,id,'customers.payments.read' FROM tenant_roles WHERE name IN ('Administrador','Atendente') ON CONFLICT DO NOTHING;
                INSERT INTO role_permissions (tenant_id,role_id,permission)
                    SELECT tenant_id,id,'customers.payments.manage' FROM tenant_roles WHERE name IN ('Administrador','Atendente') ON CONFLICT DO NOTHING;
                ALTER TABLE tenant_roles FORCE ROW LEVEL SECURITY;
                ALTER TABLE role_permissions FORCE ROW LEVEL SECURITY;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "order_payments");
            migrationBuilder.Sql("DROP FUNCTION protect_order_payment();");
            migrationBuilder.Sql("ALTER TABLE role_permissions NO FORCE ROW LEVEL SECURITY; DELETE FROM role_permissions WHERE permission IN ('customers.payments.read','customers.payments.manage'); ALTER TABLE role_permissions FORCE ROW LEVEL SECURITY;");
        }
    }
}
