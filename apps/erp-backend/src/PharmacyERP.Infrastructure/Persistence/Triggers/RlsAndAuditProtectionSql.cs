using Microsoft.EntityFrameworkCore.Metadata;

namespace PharmacyERP.Infrastructure.Persistence.Triggers;

public static class RlsAndAuditProtectionSql
{
    public static readonly IReadOnlyList<(string Schema, string Table)> Stage1TenantBoundTables = new List<(string, string)>
    {
        ("identity", "ORGANIZATION"),
        ("identity", "BRANCH"),
        ("identity", "EMPLOYEE"),
        ("identity", "USER_ACCOUNT"),
        ("identity", "USER_BRANCH_ACCESS"),
        ("identity", "USER_REFRESH_TOKEN"),
        ("identity", "BRANCH_ENROLLMENT"),
        ("catalog", "PRODUCT_CATEGORY"),
        ("catalog", "PRODUCT"),
        ("catalog", "PRODUCT_UOM"),
        ("catalog", "PRODUCT_REORDER_RULE"),
        ("inventory", "INVENTORY_LOCATION"),
        ("inventory", "INVENTORY_BATCH"),
        ("inventory", "STOCK_BALANCE"),
        ("inventory", "INVENTORY_TXN"),
        ("inventory", "INVENTORY_TXN_LINE"),
        ("integration", "OUTBOX_EVENT_CURSOR"),
        ("integration", "OUTBOX_EVENT"),
        ("integration", "IDEMPOTENCY_RECORD"),
        ("integration", "AUDIT_LOG")
    };

    public static readonly IReadOnlyList<(string Schema, string Table)> Stage2TenantBoundTables = new List<(string, string)>
    {
        ("sales", "SALES_ORDER"),
        ("sales", "SALES_ORDER_LINE"),
        ("sales", "SALES_INVOICE"),
        ("sales", "SALES_INVOICE_LINE"),
        ("sales", "SALES_PAYMENT"),
        ("sales", "SALES_RETURN"),
        ("sales", "SALES_RETURN_LINE"),
        ("sales", "SALES_REFUND"),
        ("integration", "SYNC_OUTBOX"),
        ("integration", "SYNC_INBOX"),
        ("integration", "SYNC_BRANCH_CURSOR")
    };

    public static readonly IReadOnlyList<(string Schema, string Table)> Stage3TenantBoundTables = new List<(string, string)>
    {
        ("purchasing", "SUPPLIER"),
        ("purchasing", "SUPPLIER_PRODUCT"),
        ("purchasing", "PURCHASE_ORDER"),
        ("purchasing", "PURCHASE_ORDER_LINE"),
        ("purchasing", "SUPPLIER_PAYMENT"),
        ("purchasing", "VENDOR_RETURN"),
        ("purchasing", "VENDOR_RETURN_LINE")
    };

    public static readonly IReadOnlyList<(string Schema, string Table)> SyncAdminTenantBoundTables = new List<(string, string)>
    {
        ("integration", "SYNC_CONFLICT_RECONCILIATION")
    };

    public static readonly IReadOnlyList<(string Schema, string Table)> TenantBoundTables =
        Stage1TenantBoundTables
            .Concat(Stage2TenantBoundTables)
            .Concat(Stage3TenantBoundTables)
            .Concat(SyncAdminTenantBoundTables)
            .ToArray();

    public static IReadOnlyList<(string Schema, string Table)> GetTenantBoundTablesFromModel(IModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        return model.GetEntityTypes()
            .Where(et =>
            {
                var prop = et.FindProperty("OrganizationId");
                return prop != null && prop.ClrType == typeof(Guid) && !string.IsNullOrWhiteSpace(et.GetTableName());
            })
            .Select(et => (Schema: et.GetSchema() ?? "public", Table: et.GetTableName()!))
            .Distinct()
            .OrderBy(t => t.Schema, StringComparer.Ordinal)
            .ThenBy(t => t.Table, StringComparer.Ordinal)
            .ToArray();
    }

    public static string GenerateEnableRlsSql(string schema, string tableName)
    {
        if (string.IsNullOrWhiteSpace(schema)) throw new ArgumentException("Schema is required.", nameof(schema));
        if (string.IsNullOrWhiteSpace(tableName)) throw new ArgumentException("Table name is required.", nameof(tableName));

        return $@"
ALTER TABLE {schema}.""{tableName}"" ENABLE ROW LEVEL SECURITY;
ALTER TABLE {schema}.""{tableName}"" FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation_policy ON {schema}.""{tableName}"";
CREATE POLICY tenant_isolation_policy ON {schema}.""{tableName}""
    USING (
        COALESCE(current_setting('app.system_bypass', true), 'false') = 'true'
        OR organization_id = NULLIF(current_setting('app.organization_id', true), '')::uuid
    )
    WITH CHECK (
        COALESCE(current_setting('app.system_bypass', true), 'false') = 'true'
        OR organization_id = NULLIF(current_setting('app.organization_id', true), '')::uuid
    );";
    }

    public static string GenerateAuditLogImmutabilityTriggerSql()
    {
        return @"
CREATE OR REPLACE FUNCTION integration.prevent_audit_log_mutation()
RETURNS TRIGGER AS $$
BEGIN
    RAISE EXCEPTION 'integration.AUDIT_LOG is append-only. UPDATE and DELETE operations are strictly forbidden.';
END;
$$ LANGUAGE plpgsql;

DROP TRIGGER IF EXISTS trg_audit_log_immutable ON integration.""AUDIT_LOG"";
CREATE TRIGGER trg_audit_log_immutable
BEFORE UPDATE OR DELETE ON integration.""AUDIT_LOG""
FOR EACH ROW EXECUTE FUNCTION integration.prevent_audit_log_mutation();";
    }

    // Keep the historical Stage 1 migration replay scoped strictly to the 20 Stage 1 tables so
    // replaying Stage1InitialSchemaAndSecurity never targets Stage 2 tables before they exist.
    public static string GenerateCompleteStage1SecuritySql()
        => GenerateCompleteStage1SecuritySql(Stage1TenantBoundTables);

    /// <summary>
    /// Generates <c>ENABLE</c> + <c>FORCE ROW LEVEL SECURITY</c> and <c>tenant_isolation_policy</c>
    /// SQL for the 11 tenant-bound tables introduced by Stage 2 Sales and Offline Sync.
    /// </summary>
    public static string GenerateStage2RlsSql()
        => string.Join(Environment.NewLine, Stage2TenantBoundTables.Select(t => GenerateEnableRlsSql(t.Schema, t.Table)));

    /// <summary>
    /// Generates <c>ENABLE</c> + <c>FORCE ROW LEVEL SECURITY</c> and <c>tenant_isolation_policy</c>
    /// SQL for the 7 tenant-bound tables introduced by Stage 3 Purchasing.
    /// </summary>
    public static string GenerateStage3RlsSql()
        => string.Join(
            Environment.NewLine,
            Stage3TenantBoundTables.Select(t =>
                string.Equals(t.Schema, "purchasing", StringComparison.Ordinal)
                && string.Equals(t.Table, "SUPPLIER_PRODUCT", StringComparison.Ordinal)
                    // SUPPLIER_PRODUCT is added in Stage3SupplierCatalogAndReceivingMetadata after the
                    // immutable Stage3PurchasingAndSync migration executes GenerateStage3RlsSql().
                    ? $@"
DO $$
BEGIN
    IF to_regclass('purchasing.""SUPPLIER_PRODUCT""') IS NOT NULL THEN
{GenerateEnableRlsSql(t.Schema, t.Table)}
    END IF;
END
$$;"
                    : GenerateEnableRlsSql(t.Schema, t.Table)));

    /// <summary>
    /// Generates <c>ENABLE</c> + <c>FORCE ROW LEVEL SECURITY</c> and <c>tenant_isolation_policy</c>
    /// SQL for the tenant-bound tables introduced by the Sync Conflict Admin &amp; Reconciliation module.
    /// </summary>
    public static string GenerateSyncAdminRlsSql()
        => string.Join(Environment.NewLine, SyncAdminTenantBoundTables.Select(t => GenerateEnableRlsSql(t.Schema, t.Table)));

    public static string GenerateCompleteStage1SecuritySql(IModel model)
        => GenerateCompleteStage1SecuritySql(GetTenantBoundTablesFromModel(model));

    private static string GenerateCompleteStage1SecuritySql(IEnumerable<(string Schema, string Table)> tables)
    {
        var scripts = tables
            .Select(t => GenerateEnableRlsSql(t.Schema, t.Table))
            .ToList();

        scripts.Add(GenerateAuditLogImmutabilityTriggerSql());
        return string.Join(Environment.NewLine, scripts);
    }

    public static string GenerateDropStage1SecuritySql()
    {
        return @"
DROP TRIGGER IF EXISTS trg_audit_log_immutable ON integration.""AUDIT_LOG"";
DROP FUNCTION IF EXISTS integration.prevent_audit_log_mutation();
DROP TRIGGER IF EXISTS trg_prevent_posted_inventory_txn_line_mutation ON inventory.""INVENTORY_TXN_LINE"";
DROP TRIGGER IF EXISTS trg_prevent_posted_inventory_txn_mutation ON inventory.""INVENTORY_TXN"";
DROP FUNCTION IF EXISTS inventory.fn_prevent_posted_inventory_txn_line_mutation();
DROP FUNCTION IF EXISTS inventory.fn_prevent_posted_inventory_txn_mutation();";
    }
}