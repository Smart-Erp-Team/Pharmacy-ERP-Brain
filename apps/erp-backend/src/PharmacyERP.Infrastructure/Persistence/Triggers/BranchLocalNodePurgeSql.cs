namespace PharmacyERP.Infrastructure.Persistence.Triggers;

/// <summary>
/// PostgreSQL <c>SECURITY DEFINER</c> function owned by <c>erp_migrator</c> that atomically purges all
/// 31 ERP tables on a <c>BranchLocal</c> node during Admin-authorized decommission (<c>POST /api/v1/local-node/reset</c>)
/// without granting broad <c>DELETE</c> or <c>TRUNCATE</c> privileges to <c>erp_app</c>.
/// </summary>
public static class BranchLocalNodePurgeSql
{
    public const string CreateFunctionSql = @"
CREATE OR REPLACE FUNCTION integration.fn_purge_branch_local_node_data(
    p_organization_id uuid,
    p_branch_id uuid
)
RETURNS void
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public
AS $$
BEGIN
    IF p_organization_id IS NULL OR p_organization_id = '00000000-0000-0000-0000-000000000000'::uuid THEN
        RAISE EXCEPTION 'Valid organization_id is required to purge BranchLocal node data.'
            USING ERRCODE = 'P0001';
    END IF;

    -- Enable transaction-local RLS bypass strictly inside this SECURITY DEFINER guard block so
    -- multi-tenant / Cloud-hub detection inspects all rows across the database.
    PERFORM set_config('app.system_bypass', 'true', true);

    -- Guard 1: Refuse purge if ANY unsynced offline SYNC_OUTBOX operation still exists.
    IF EXISTS (
        SELECT 1
        FROM integration.""SYNC_OUTBOX""
        WHERE synced_at IS NULL
        LIMIT 1
    ) THEN
        PERFORM set_config('app.system_bypass', 'false', true);
        RAISE EXCEPTION 'Cannot reset local node while pending SYNC_OUTBOX operations remain unsynced.'
            USING ERRCODE = 'P0001';
    END IF;

    -- Guard 2: Refuse purge if SYNC_INBOX has rows (indicates a Cloud hub database).
    IF EXISTS (
        SELECT 1
        FROM integration.""SYNC_INBOX""
        LIMIT 1
    ) THEN
        PERFORM set_config('app.system_bypass', 'false', true);
        RAISE EXCEPTION 'Refusing to purge database: integration.SYNC_INBOX is non-empty (Cloud hub detected).'
            USING ERRCODE = 'P0001';
    END IF;

    -- Guard 3: Refuse purge if BRANCH_ENROLLMENT has rows (only Cloud hubs persist enrollment tokens).
    IF EXISTS (
        SELECT 1
        FROM identity.""BRANCH_ENROLLMENT""
        LIMIT 1
    ) THEN
        PERFORM set_config('app.system_bypass', 'false', true);
        RAISE EXCEPTION 'Refusing to purge database: identity.BRANCH_ENROLLMENT is non-empty (Cloud hub detected).'
            USING ERRCODE = 'P0001';
    END IF;

    -- Guard 4: Refuse purge if more than one organization exists (multi-tenant Cloud hub protection).
    IF EXISTS (
        SELECT 1
        FROM identity.""ORGANIZATION""
        WHERE organization_id <> p_organization_id
        LIMIT 1
    ) THEN
        PERFORM set_config('app.system_bypass', 'false', true);
        RAISE EXCEPTION 'Refusing to purge database: multiple organizations detected (Cloud hub protection).'
            USING ERRCODE = 'P0001';
    END IF;

    -- Atomically truncate all 31 ERP operational, sync, catalog, and identity tables (leaving __EFMigrationsHistory intact).
    TRUNCATE TABLE
        sales.""SALES_REFUND"",
        sales.""SALES_RETURN_LINE"",
        sales.""SALES_RETURN"",
        sales.""SALES_PAYMENT"",
        sales.""SALES_INVOICE_LINE"",
        sales.""SALES_INVOICE"",
        sales.""SALES_ORDER_LINE"",
        sales.""SALES_ORDER"",
        inventory.""INVENTORY_TXN_LINE"",
        inventory.""INVENTORY_TXN"",
        inventory.""STOCK_BALANCE"",
        inventory.""INVENTORY_BATCH"",
        inventory.""INVENTORY_LOCATION"",
        catalog.""PRODUCT_REORDER_RULE"",
        catalog.""PRODUCT_UOM"",
        catalog.""PRODUCT"",
        catalog.""PRODUCT_CATEGORY"",
        integration.""SYNC_OUTBOX"",
        integration.""SYNC_INBOX"",
        integration.""SYNC_BRANCH_CURSOR"",
        integration.""OUTBOX_EVENT"",
        integration.""OUTBOX_EVENT_CURSOR"",
        integration.""IDEMPOTENCY_RECORD"",
        integration.""AUDIT_LOG"",
        identity.""USER_REFRESH_TOKEN"",
        identity.""USER_BRANCH_ACCESS"",
        identity.""USER_ACCOUNT"",
        identity.""EMPLOYEE"",
        identity.""BRANCH_ENROLLMENT"",
        identity.""BRANCH"",
        identity.""ORGANIZATION""
    RESTART IDENTITY;

    PERFORM set_config('app.system_bypass', 'false', true);
END;
$$;

REVOKE ALL ON FUNCTION integration.fn_purge_branch_local_node_data(uuid, uuid) FROM PUBLIC;

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'erp_app') THEN
        GRANT EXECUTE ON FUNCTION integration.fn_purge_branch_local_node_data(uuid, uuid) TO erp_app;
    END IF;
END
$$;
";

    public const string DropFunctionSql = @"
DROP FUNCTION IF EXISTS integration.fn_purge_branch_local_node_data(uuid, uuid);
";
}