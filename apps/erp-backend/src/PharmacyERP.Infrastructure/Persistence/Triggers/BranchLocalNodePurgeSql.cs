namespace PharmacyERP.Infrastructure.Persistence.Triggers;

/// <summary>
/// PostgreSQL <c>SECURITY DEFINER</c> helper function owned by <c>erp_migrator</c> that atomically
/// purges all 39 local ERP tables during an Admin-authorized <c>BranchLocal</c> decommission reset
/// after re-verifying zero pending <c>SYNC_OUTBOX</c> operations and Cloud-hub safety guards.
/// </summary>
public static class BranchLocalNodePurgeSql
{
    public const string CreateFunctionSql = @"
CREATE OR REPLACE FUNCTION integration.fn_purge_branch_local_node_data(
    p_organization_id uuid,
    p_branch_id uuid)
RETURNS void
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public
AS $$
DECLARE
    v_pending_outbox bigint;
    v_inbox_count bigint;
    v_enrollment_count bigint;
    v_org_count bigint;
    v_target_org_exists boolean;
    v_branch_count bigint;
    v_target_branch_exists boolean;
BEGIN
    IF p_organization_id IS NULL OR p_organization_id = '00000000-0000-0000-0000-000000000000'::uuid THEN
        RAISE EXCEPTION 'OrganizationId is required to purge BranchLocal node data.'
            USING ERRCODE = 'P0001';
    END IF;

    IF p_branch_id IS NULL OR p_branch_id = '00000000-0000-0000-0000-000000000000'::uuid THEN
        RAISE EXCEPTION 'BranchId is required to purge BranchLocal node data.'
            USING ERRCODE = 'P0001';
    END IF;

    -- Guard 1: Refuse purge if any offline SYNC_OUTBOX operation has not yet synced to Cloud.
    SELECT COUNT(*) INTO v_pending_outbox
    FROM integration.""SYNC_OUTBOX""
    WHERE synced_at IS NULL;

    IF v_pending_outbox > 0 THEN
        RAISE EXCEPTION 'Cannot purge BranchLocal node data while % pending SYNC_OUTBOX operation(s) remain unsynced.', v_pending_outbox
            USING ERRCODE = 'P0001';
    END IF;

    -- Guard 2: Refuse purge if SYNC_INBOX has rows (protects Cloud hub databases).
    SELECT COUNT(*) INTO v_inbox_count
    FROM integration.""SYNC_INBOX"";

    IF v_inbox_count > 0 THEN
        RAISE EXCEPTION 'Refusing to purge database containing SYNC_INBOX rows (Cloud hub protection).'
            USING ERRCODE = 'P0001';
    END IF;

    -- Guard 3: Refuse purge if BRANCH_ENROLLMENT has rows (protects Cloud hub databases).
    SELECT COUNT(*) INTO v_enrollment_count
    FROM identity.""BRANCH_ENROLLMENT"";

    IF v_enrollment_count > 0 THEN
        RAISE EXCEPTION 'Refusing to purge database containing BRANCH_ENROLLMENT rows (Cloud hub protection).'
            USING ERRCODE = 'P0001';
    END IF;

    -- Guard 4: Refuse purge if more than one organization exists or if the tenant does not match.
    SELECT COUNT(*) INTO v_org_count
    FROM identity.""ORGANIZATION"";

    IF v_org_count > 1 THEN
        RAISE EXCEPTION 'Refusing to purge database containing multiple organizations (multi-tenant Cloud hub protection).'
            USING ERRCODE = 'P0001';
    END IF;

    IF v_org_count = 1 THEN
        SELECT EXISTS (
            SELECT 1
            FROM identity.""ORGANIZATION""
            WHERE organization_id = p_organization_id
        ) INTO v_target_org_exists;

        IF NOT v_target_org_exists THEN
            RAISE EXCEPTION 'Refusing to purge database because the stored organization does not match p_organization_id.'
                USING ERRCODE = 'P0001';
        END IF;

        SELECT COUNT(*) INTO v_branch_count
        FROM identity.""BRANCH""
        WHERE organization_id = p_organization_id;

        IF v_branch_count > 0 THEN
            SELECT EXISTS (
                SELECT 1
                FROM identity.""BRANCH""
                WHERE organization_id = p_organization_id
                  AND branch_id = p_branch_id
            ) INTO v_target_branch_exists;

            IF NOT v_target_branch_exists THEN
                RAISE EXCEPTION 'Refusing to purge database because p_branch_id does not exist in identity.BRANCH for p_organization_id.'
                    USING ERRCODE = 'P0001';
            END IF;
        END IF;
    END IF;

    TRUNCATE TABLE
        purchasing.""VENDOR_RETURN_LINE"",
        purchasing.""VENDOR_RETURN"",
        purchasing.""SUPPLIER_PAYMENT"",
        purchasing.""PURCHASE_ORDER_LINE"",
        purchasing.""PURCHASE_ORDER"",
        purchasing.""SUPPLIER_PRODUCT"",
        purchasing.""SUPPLIER"",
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
        integration.""SYNC_CONFLICT_RECONCILIATION"",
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
        identity.""ORGANIZATION"";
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