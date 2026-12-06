using Microsoft.EntityFrameworkCore.Migrations;
using PharmacyERP.Infrastructure.Persistence.Security;
using PharmacyERP.Infrastructure.Persistence.Triggers;

#nullable disable

namespace PharmacyERP.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Stage2GlobalAuditHardening : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_INVENTORY_TXN_LINE_organization_id_branch_id_location_id",
                schema: "inventory",
                table: "INVENTORY_TXN_LINE");

            migrationBuilder.DropIndex(
                name: "IX_INVENTORY_TXN_organization_id_reverses_inventory_txn_id",
                schema: "inventory",
                table: "INVENTORY_TXN");

            migrationBuilder.CreateIndex(
                name: "IX_SALES_RETURN_org_received_at_return_id",
                schema: "sales",
                table: "SALES_RETURN",
                columns: new[] { "organization_id", "received_at", "return_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_ORDER_org_branch_created_at_order_id",
                schema: "sales",
                table: "SALES_ORDER",
                columns: new[] { "organization_id", "branch_id", "created_at", "sales_order_id" });

            migrationBuilder.CreateIndex(
                name: "IX_INVENTORY_TXN_LINE_org_branch_loc_batch",
                schema: "inventory",
                table: "INVENTORY_TXN_LINE",
                columns: new[] { "organization_id", "branch_id", "location_id", "batch_id" });

            migrationBuilder.CreateIndex(
                name: "IX_INVENTORY_TXN_org_reverses_txn",
                schema: "inventory",
                table: "INVENTORY_TXN",
                columns: new[] { "organization_id", "reverses_inventory_txn_id" },
                unique: true,
                filter: "reverses_inventory_txn_id IS NOT NULL AND status <> 'CANCELLED'");

            migrationBuilder.CreateIndex(
                name: "IX_IDEMPOTENCY_RECORD_global_org_create",
                schema: "integration",
                table: "IDEMPOTENCY_RECORD",
                columns: new[] { "operation_scope", "idempotency_key" },
                unique: true,
                filter: "operation_scope = 'identity.organization.create'");

            migrationBuilder.AddForeignKey(
                name: "FK_AUDIT_LOG_ORGANIZATION_organization_id",
                schema: "integration",
                table: "AUDIT_LOG",
                column: "organization_id",
                principalSchema: "identity",
                principalTable: "ORGANIZATION",
                principalColumn: "organization_id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_IDEMPOTENCY_RECORD_ORGANIZATION_organization_id",
                schema: "integration",
                table: "IDEMPOTENCY_RECORD",
                column: "organization_id",
                principalSchema: "identity",
                principalTable: "ORGANIZATION",
                principalColumn: "organization_id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PRODUCT_CATEGORY_ORGANIZATION_organization_id",
                schema: "catalog",
                table: "PRODUCT_CATEGORY",
                column: "organization_id",
                principalSchema: "identity",
                principalTable: "ORGANIZATION",
                principalColumn: "organization_id",
                onDelete: ReferentialAction.Restrict);

            // Re-apply hardened inventory/sales/sync immutability triggers and least-privilege erp_app grants.
            migrationBuilder.Sql(InventoryLedgerImmutabilitySql.CreateFunctionAndTriggerSql);
            migrationBuilder.Sql(SalesImmutabilityAndSourceConstraintSql.CreateFunctionsAndTriggersSql);
            migrationBuilder.Sql(DatabaseRoleSecuritySql.GenerateAppRoleGrantsSql());
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DROP TRIGGER IF EXISTS trg_prevent_post_commit_sales_return_line_insert ON sales.""SALES_RETURN_LINE"";
DROP TRIGGER IF EXISTS trg_prevent_post_commit_sales_invoice_line_insert ON sales.""SALES_INVOICE_LINE"";
DROP FUNCTION IF EXISTS sales.fn_prevent_post_commit_sales_return_line_insert();
DROP FUNCTION IF EXISTS sales.fn_prevent_post_commit_sales_invoice_line_insert();

DROP TRIGGER IF EXISTS trg_prevent_sync_inbox_result_code_mutation ON integration.""SYNC_INBOX"";
CREATE OR REPLACE FUNCTION integration.fn_prevent_sync_inbox_result_code_mutation()
RETURNS TRIGGER AS $$
BEGIN
    IF OLD.result_code IS NOT NULL AND NEW.result_code IS DISTINCT FROM OLD.result_code THEN
        RAISE EXCEPTION 'integration.SYNC_INBOX.result_code is terminal once set and cannot be changed from % to %.', OLD.result_code, NEW.result_code;
    END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;
CREATE TRIGGER trg_prevent_sync_inbox_result_code_mutation
BEFORE UPDATE ON integration.""SYNC_INBOX""
FOR EACH ROW EXECUTE FUNCTION integration.fn_prevent_sync_inbox_result_code_mutation();

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'erp_app') THEN
        IF EXISTS (SELECT 1 FROM information_schema.schemata WHERE schema_name = 'sales') THEN
            GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA sales TO erp_app;
        END IF;
        IF to_regclass('integration.""SYNC_INBOX""') IS NOT NULL THEN
            GRANT SELECT, INSERT, UPDATE, DELETE ON integration.""SYNC_INBOX"" TO erp_app;
        END IF;
    END IF;
END
$$;");
            migrationBuilder.DropForeignKey(
                name: "FK_AUDIT_LOG_ORGANIZATION_organization_id",
                schema: "integration",
                table: "AUDIT_LOG");

            migrationBuilder.DropForeignKey(
                name: "FK_IDEMPOTENCY_RECORD_ORGANIZATION_organization_id",
                schema: "integration",
                table: "IDEMPOTENCY_RECORD");

            migrationBuilder.DropForeignKey(
                name: "FK_PRODUCT_CATEGORY_ORGANIZATION_organization_id",
                schema: "catalog",
                table: "PRODUCT_CATEGORY");

            migrationBuilder.DropIndex(
                name: "IX_SALES_RETURN_org_received_at_return_id",
                schema: "sales",
                table: "SALES_RETURN");

            migrationBuilder.DropIndex(
                name: "IX_SALES_ORDER_org_branch_created_at_order_id",
                schema: "sales",
                table: "SALES_ORDER");

            migrationBuilder.DropIndex(
                name: "IX_INVENTORY_TXN_LINE_org_branch_loc_batch",
                schema: "inventory",
                table: "INVENTORY_TXN_LINE");

            migrationBuilder.DropIndex(
                name: "IX_INVENTORY_TXN_org_reverses_txn",
                schema: "inventory",
                table: "INVENTORY_TXN");

            migrationBuilder.DropIndex(
                name: "IX_IDEMPOTENCY_RECORD_global_org_create",
                schema: "integration",
                table: "IDEMPOTENCY_RECORD");

            migrationBuilder.CreateIndex(
                name: "IX_INVENTORY_TXN_LINE_organization_id_branch_id_location_id",
                schema: "inventory",
                table: "INVENTORY_TXN_LINE",
                columns: new[] { "organization_id", "branch_id", "location_id" });

            migrationBuilder.CreateIndex(
                name: "IX_INVENTORY_TXN_organization_id_reverses_inventory_txn_id",
                schema: "inventory",
                table: "INVENTORY_TXN",
                columns: new[] { "organization_id", "reverses_inventory_txn_id" });
        }
    }
}
