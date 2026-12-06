using PharmacyERP.Infrastructure.Persistence.Security;
using PharmacyERP.Infrastructure.Persistence.Triggers;

namespace PharmacyERP.UnitTests.Infrastructure;

/// <summary>
/// Unit tests verifying Stage 2 PostgreSQL RLS SQL, least-privilege role provisioning scripts,
/// and sales/sync immutability and deferred source-line ownership trigger definitions.
/// </summary>
public sealed class Stage2SecuritySqlTests
{
    [Fact]
    public void GenerateStage2RlsSql_CoversAllElevenStage2Tables_AndExcludesStage1Tables()
    {
        var stage2Sql = RlsAndAuditProtectionSql.GenerateStage2RlsSql();

        Assert.Equal(11, RlsAndAuditProtectionSql.Stage2TenantBoundTables.Count);

        foreach (var (schema, table) in RlsAndAuditProtectionSql.Stage2TenantBoundTables)
        {
            var qualifiedName = $"{schema}.\"{table}\"";
            Assert.Contains($"ALTER TABLE {qualifiedName} ENABLE ROW LEVEL SECURITY;", stage2Sql);
            Assert.Contains($"ALTER TABLE {qualifiedName} FORCE ROW LEVEL SECURITY;", stage2Sql);
            Assert.Contains($"CREATE POLICY tenant_isolation_policy ON {qualifiedName}", stage2Sql);
        }

        foreach (var (schema, table) in RlsAndAuditProtectionSql.Stage1TenantBoundTables)
        {
            var qualifiedName = $"{schema}.\"{table}\"";
            Assert.DoesNotContain(qualifiedName, stage2Sql);
        }
    }

    [Fact]
    public void RoleProvisioningTemplateAndScript_BothIncludeSalesSchemaAndDefaultPrivileges()
    {
        var templateSql = DatabaseRoleSecuritySql.GenerateRoleProvisioningTemplateSql();
        var scriptPath = ResolveProvisionDbRolesScriptPath();
        var scriptSql = File.ReadAllText(scriptPath);

        var requiredStatements = new[]
        {
            "CREATE SCHEMA IF NOT EXISTS sales AUTHORIZATION erp_migrator;",
            "GRANT USAGE ON SCHEMA sales TO erp_app;",
            "ALTER DEFAULT PRIVILEGES FOR ROLE erp_migrator IN SCHEMA sales"
        };

        foreach (var statement in requiredStatements)
        {
            Assert.Contains(statement, templateSql);
            Assert.Contains(statement, scriptSql);
        }

        Assert.Contains("GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO erp_app;", templateSql);
        Assert.Contains("GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO erp_app;", scriptSql);
    }

    [Fact]
    public void GenerateAppRoleGrantsSql_GuardsStage2Objects_AndRestrictsAuditLogToSelectAndInsert()
    {
        var grantsSql = DatabaseRoleSecuritySql.GenerateAppRoleGrantsSql();

        Assert.Contains("REVOKE ALL ON integration.\"AUDIT_LOG\" FROM erp_app;", grantsSql);
        Assert.Contains("GRANT SELECT, INSERT ON integration.\"AUDIT_LOG\" TO erp_app;", grantsSql);
        Assert.DoesNotContain("UPDATE, DELETE ON integration.\"AUDIT_LOG\"", grantsSql);

        Assert.Contains("IF EXISTS (SELECT 1 FROM information_schema.schemata WHERE schema_name = 'sales') THEN", grantsSql);
        Assert.Contains("GRANT USAGE ON SCHEMA sales TO erp_app;", grantsSql);
        Assert.Contains("GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA sales TO erp_app;", grantsSql);
        Assert.Contains("REVOKE UPDATE, DELETE ON sales.\"SALES_INVOICE_LINE\" FROM erp_app;", grantsSql);
        Assert.Contains("REVOKE UPDATE, DELETE ON sales.\"SALES_PAYMENT\" FROM erp_app;", grantsSql);
        Assert.Contains("REVOKE UPDATE, DELETE ON sales.\"SALES_REFUND\" FROM erp_app;", grantsSql);
        Assert.Contains("REVOKE DELETE ON sales.\"SALES_INVOICE\" FROM erp_app;", grantsSql);

        Assert.Contains("IF to_regclass('integration.\"SYNC_OUTBOX\"') IS NOT NULL THEN", grantsSql);
        Assert.Contains("GRANT SELECT, INSERT, UPDATE, DELETE ON integration.\"SYNC_OUTBOX\" TO erp_app;", grantsSql);

        Assert.Contains("IF to_regclass('integration.\"SYNC_INBOX\"') IS NOT NULL THEN", grantsSql);
        Assert.Contains("REVOKE ALL ON integration.\"SYNC_INBOX\" FROM erp_app;", grantsSql);
        Assert.Contains("GRANT SELECT, INSERT, UPDATE ON integration.\"SYNC_INBOX\" TO erp_app;", grantsSql);

        Assert.Contains("IF to_regclass('integration.\"SYNC_BRANCH_CURSOR\"') IS NOT NULL THEN", grantsSql);
        Assert.Contains("GRANT SELECT, INSERT, UPDATE, DELETE ON integration.\"SYNC_BRANCH_CURSOR\" TO erp_app;", grantsSql);
    }

    [Fact]
    public void SalesImmutabilityAndSourceConstraintSql_DefinesAndDropsAllSevenFunctionsAndTenTriggers()
    {
        var createSql = SalesImmutabilityAndSourceConstraintSql.CreateFunctionsAndTriggersSql;
        var dropSql = SalesImmutabilityAndSourceConstraintSql.DropFunctionsAndTriggersSql;

        var expectedFunctions = new[]
        {
            "sales.fn_prevent_sales_invoice_mutation()",
            "sales.fn_prevent_immutable_sales_record_mutation()",
            "sales.fn_prevent_posted_sales_return_mutation()",
            "integration.fn_prevent_sync_inbox_result_code_mutation()",
            "sales.fn_prevent_post_commit_sales_invoice_line_insert()",
            "sales.fn_prevent_post_commit_sales_return_line_insert()",
            "inventory.fn_verify_txn_line_source_ownership()"
        };

        var expectedTriggers = new[]
        {
            ("trg_prevent_sales_invoice_mutation", "sales.\"SALES_INVOICE\""),
            ("trg_prevent_sales_invoice_line_mutation", "sales.\"SALES_INVOICE_LINE\""),
            ("trg_prevent_sales_payment_mutation", "sales.\"SALES_PAYMENT\""),
            ("trg_prevent_sales_refund_mutation", "sales.\"SALES_REFUND\""),
            ("trg_prevent_posted_sales_return_mutation", "sales.\"SALES_RETURN\""),
            ("trg_prevent_posted_sales_return_line_mutation", "sales.\"SALES_RETURN_LINE\""),
            ("trg_prevent_sync_inbox_result_code_mutation", "integration.\"SYNC_INBOX\""),
            ("trg_prevent_post_commit_sales_invoice_line_insert", "sales.\"SALES_INVOICE_LINE\""),
            ("trg_prevent_post_commit_sales_return_line_insert", "sales.\"SALES_RETURN_LINE\""),
            ("trg_verify_txn_line_source_ownership", "inventory.\"INVENTORY_TXN_LINE\"")
        };

        foreach (var functionSignature in expectedFunctions)
        {
            Assert.Contains($"CREATE OR REPLACE FUNCTION {functionSignature}", createSql);
            Assert.Contains($"DROP FUNCTION IF EXISTS {functionSignature};", dropSql);
        }

        foreach (var (triggerName, tableName) in expectedTriggers)
        {
            Assert.Contains($"DROP TRIGGER IF EXISTS {triggerName} ON {tableName};", createSql);
            Assert.Contains(triggerName, createSql);
            Assert.Contains($"DROP TRIGGER IF EXISTS {triggerName} ON {tableName};", dropSql);
        }

        // Verify SYNC_INBOX blocks both UPDATE and DELETE.
        Assert.Contains("BEFORE UPDATE OR DELETE ON integration.\"SYNC_INBOX\"", createSql);

        // Verify posted return line BEFORE trigger fires only on UPDATE/DELETE while post-commit guard uses AFTER INSERT trigger.
        Assert.Contains("BEFORE UPDATE OR DELETE ON sales.\"SALES_RETURN_LINE\"", createSql);
        Assert.DoesNotContain("BEFORE INSERT OR UPDATE OR DELETE ON sales.\"SALES_RETURN_LINE\"", createSql);
        Assert.Contains("CREATE TRIGGER trg_prevent_post_commit_sales_invoice_line_insert", createSql);
        Assert.Contains("CREATE TRIGGER trg_prevent_post_commit_sales_return_line_insert", createSql);

        // Verify source ownership trigger is a deferred constraint trigger.
        Assert.Contains("CREATE CONSTRAINT TRIGGER trg_verify_txn_line_source_ownership", createSql);
        Assert.Contains("DEFERRABLE INITIALLY DEFERRED", createSql);

        // Verify InventoryLedgerImmutabilitySql checks NEW.inventory_txn_id on UPDATE and scopes by organization_id.
        Assert.Contains("NEW.inventory_txn_id IS DISTINCT FROM OLD.inventory_txn_id", InventoryLedgerImmutabilitySql.CreateFunctionAndTriggerSql);
        Assert.Contains("organization_id = NEW.organization_id", InventoryLedgerImmutabilitySql.CreateFunctionAndTriggerSql);

        // Verify DropFunctionsAndTriggersSql drops every trigger before dropping any function.
        var lastDropTriggerIndex = dropSql.LastIndexOf("DROP TRIGGER IF EXISTS", StringComparison.Ordinal);
        var firstDropFunctionIndex = dropSql.IndexOf("DROP FUNCTION IF EXISTS", StringComparison.Ordinal);
        Assert.True(lastDropTriggerIndex >= 0 && firstDropFunctionIndex > lastDropTriggerIndex);
    }

    private static string ResolveProvisionDbRolesScriptPath()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current != null)
        {
            var candidate = Path.Combine(
                current.FullName,
                "src",
                "PharmacyERP.Infrastructure",
                "Persistence",
                "Security",
                "provision_db_roles.sql");

            if (File.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        throw new FileNotFoundException("Could not locate provision_db_roles.sql relative to test output directory.");
    }
}
