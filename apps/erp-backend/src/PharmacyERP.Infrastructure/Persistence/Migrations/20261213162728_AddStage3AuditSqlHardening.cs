using Microsoft.EntityFrameworkCore.Migrations;
using PharmacyERP.Infrastructure.Persistence.Triggers;

#nullable disable

namespace PharmacyERP.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStage3AuditSqlHardening : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(PurchasingImmutabilityAndSourceConstraintSql.CreateFunctionsAndTriggersSql);
            migrationBuilder.Sql(BranchLocalNodePurgeSql.CreateFunctionSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DROP TRIGGER IF EXISTS trg_verify_vendor_return_header_po_ownership ON purchasing.""VENDOR_RETURN"";
DROP TRIGGER IF EXISTS trg_verify_purchasing_txn_header_source_ownership ON inventory.""INVENTORY_TXN"";
DROP FUNCTION IF EXISTS purchasing.fn_verify_vendor_return_header_po_ownership();
DROP FUNCTION IF EXISTS inventory.fn_verify_purchasing_txn_header_source_ownership();
");
        }
    }
}
