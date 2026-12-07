using Microsoft.EntityFrameworkCore.Migrations;
using PharmacyERP.Infrastructure.Persistence.Security;
using PharmacyERP.Infrastructure.Persistence.Triggers;

#nullable disable

namespace PharmacyERP.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Stage2UxHardeningAndDeferredRefund : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_SYNC_OUTBOX_operation_type",
                schema: "integration",
                table: "SYNC_OUTBOX");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SYNC_OUTBOX_operation_type",
                schema: "integration",
                table: "SYNC_OUTBOX",
                sql: "operation_type IN ('COMPLETE_SALES_ORDER', 'POST_SALES_RETURN', 'POST_INVENTORY_ADJUSTMENT', 'RECEIVE_PURCHASE_ORDER', 'CANCEL_REMAINING_PURCHASE_ORDER', 'POST_VENDOR_RETURN', 'SETTLE_SALES_RETURN_REFUND')");

            // Apply updated posted sales return immutability trigger (permitting strictly NOT_REFUNDED -> REFUNDED
            // deferred settlement on refund_status/refund_amount) and least-privilege erp_app grants.
            migrationBuilder.Sql(SalesImmutabilityAndSourceConstraintSql.CreateFunctionsAndTriggersSql);
            migrationBuilder.Sql(DatabaseRoleSecuritySql.GenerateAppRoleGrantsSql());
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION sales.fn_prevent_posted_sales_return_mutation()
RETURNS TRIGGER AS $$
DECLARE
    parent_status VARCHAR(20);
    target_status VARCHAR(20);
BEGIN
    IF TG_TABLE_NAME = 'SALES_RETURN' THEN
        IF OLD.status = 'POSTED' THEN
            RAISE EXCEPTION 'sales.SALES_RETURN % is POSTED and immutable. % operations are strictly forbidden.', OLD.return_id, TG_OP;
        END IF;
    ELSIF TG_TABLE_NAME = 'SALES_RETURN_LINE' THEN
        SELECT status INTO parent_status
        FROM sales.""SALES_RETURN""
        WHERE organization_id = OLD.organization_id
          AND return_id = OLD.return_id;

        IF parent_status = 'POSTED' THEN
            RAISE EXCEPTION 'sales.SALES_RETURN_LINE for POSTED sales return % is immutable. % operations are strictly forbidden.', OLD.return_id, TG_OP;
        END IF;

        IF TG_OP = 'UPDATE' AND (NEW.return_id IS DISTINCT FROM OLD.return_id OR NEW.organization_id IS DISTINCT FROM OLD.organization_id) THEN
            SELECT status INTO target_status
            FROM sales.""SALES_RETURN""
            WHERE organization_id = NEW.organization_id
              AND return_id = NEW.return_id;

            IF target_status = 'POSTED' THEN
                RAISE EXCEPTION 'Cannot reassign sales.SALES_RETURN_LINE to POSTED sales return %.', NEW.return_id;
            END IF;
        END IF;
    END IF;

    IF TG_OP = 'DELETE' THEN
        RETURN OLD;
    END IF;

    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'erp_app') THEN
        IF to_regclass('sales.""SALES_RETURN""') IS NOT NULL THEN
            GRANT SELECT, INSERT, UPDATE, DELETE ON sales.""SALES_RETURN"" TO erp_app;
        END IF;

        IF to_regclass('sales.""SALES_RETURN_LINE""') IS NOT NULL THEN
            GRANT SELECT, INSERT, UPDATE, DELETE ON sales.""SALES_RETURN_LINE"" TO erp_app;
        END IF;
    END IF;
END
$$;");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SYNC_OUTBOX_operation_type",
                schema: "integration",
                table: "SYNC_OUTBOX");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SYNC_OUTBOX_operation_type",
                schema: "integration",
                table: "SYNC_OUTBOX",
                sql: "operation_type IN ('COMPLETE_SALES_ORDER', 'POST_SALES_RETURN', 'POST_INVENTORY_ADJUSTMENT', 'RECEIVE_PURCHASE_ORDER', 'CANCEL_REMAINING_PURCHASE_ORDER', 'POST_VENDOR_RETURN')");
        }
    }
}
