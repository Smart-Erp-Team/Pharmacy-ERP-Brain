using System;
using Microsoft.EntityFrameworkCore.Migrations;
using PharmacyERP.Infrastructure.Persistence.Security;
using PharmacyERP.Infrastructure.Persistence.Triggers;

#nullable disable

namespace PharmacyERP.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSyncConflictManagementAndDiscardedStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_SYNC_INBOX_processing_status",
                schema: "integration",
                table: "SYNC_INBOX");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_SYNC_INBOX_organization_id_operation_id",
                schema: "integration",
                table: "SYNC_INBOX",
                columns: new[] { "organization_id", "operation_id" });

            migrationBuilder.CreateTable(
                name: "SYNC_CONFLICT_RECONCILIATION",
                schema: "integration",
                columns: table => new
                {
                    reconciliation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    operation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_sequence = table.Column<long>(type: "bigint", nullable: false),
                    operation_type = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: true),
                    discarded_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    discarded_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    discard_reason_code = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    discard_reason_note = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: false),
                    reconciliation_status = table.Column<string>(type: "varchar(30)", maxLength: 30, nullable: false),
                    resolution_note = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true),
                    resolved_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    resolved_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    extracted_summary_json = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SYNC_CONFLICT_RECONCILIATION", x => x.reconciliation_id);
                    table.CheckConstraint("CK_SYNC_CONFLICT_RECONCILIATION_branch_sequence", "branch_sequence > 0");
                    table.CheckConstraint("CK_SYNC_CONFLICT_RECONCILIATION_resolution_consistency", "(reconciliation_status = 'PENDING_REVIEW' AND resolved_at IS NULL AND resolved_by_user_id IS NULL) OR (reconciliation_status IN ('RESOLVED_ADJUSTED', 'RESOLVED_NO_ACTION') AND resolved_at IS NOT NULL AND resolved_by_user_id IS NOT NULL)");
                    table.CheckConstraint("CK_SYNC_CONFLICT_RECONCILIATION_status", "reconciliation_status IN ('PENDING_REVIEW', 'RESOLVED_ADJUSTED', 'RESOLVED_NO_ACTION')");
                    table.ForeignKey(
                        name: "FK_SYNC_CONFLICT_RECONCILIATION_BRANCH_organization_id_branch_~",
                        columns: x => new { x.organization_id, x.branch_id },
                        principalSchema: "identity",
                        principalTable: "BRANCH",
                        principalColumns: new[] { "organization_id", "branch_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SYNC_CONFLICT_RECONCILIATION_SYNC_INBOX_organization_id_ope~",
                        columns: x => new { x.organization_id, x.operation_id },
                        principalSchema: "integration",
                        principalTable: "SYNC_INBOX",
                        principalColumns: new[] { "organization_id", "operation_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SYNC_CONFLICT_RECONCILIATION_USER_ACCOUNT_organization_id_d~",
                        columns: x => new { x.organization_id, x.discarded_by_user_id },
                        principalSchema: "identity",
                        principalTable: "USER_ACCOUNT",
                        principalColumns: new[] { "organization_id", "user_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SYNC_CONFLICT_RECONCILIATION_USER_ACCOUNT_organization_id_r~",
                        columns: x => new { x.organization_id, x.resolved_by_user_id },
                        principalSchema: "identity",
                        principalTable: "USER_ACCOUNT",
                        principalColumns: new[] { "organization_id", "user_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_SYNC_INBOX_processing_status",
                schema: "integration",
                table: "SYNC_INBOX",
                sql: "processing_status IN ('RECEIVED', 'APPLIED', 'CONFLICT', 'FAILED', 'DISCARDED')");

            migrationBuilder.CreateIndex(
                name: "IX_SYNC_CONFLICT_RECONCILIATION_organization_id_branch_id_reco~",
                schema: "integration",
                table: "SYNC_CONFLICT_RECONCILIATION",
                columns: new[] { "organization_id", "branch_id", "reconciliation_status" });

            migrationBuilder.CreateIndex(
                name: "IX_SYNC_CONFLICT_RECONCILIATION_organization_id_discarded_by_u~",
                schema: "integration",
                table: "SYNC_CONFLICT_RECONCILIATION",
                columns: new[] { "organization_id", "discarded_by_user_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SYNC_CONFLICT_RECONCILIATION_organization_id_operation_id",
                schema: "integration",
                table: "SYNC_CONFLICT_RECONCILIATION",
                columns: new[] { "organization_id", "operation_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SYNC_CONFLICT_RECONCILIATION_organization_id_reconciliation~",
                schema: "integration",
                table: "SYNC_CONFLICT_RECONCILIATION",
                columns: new[] { "organization_id", "reconciliation_status", "discarded_at" });

            migrationBuilder.CreateIndex(
                name: "IX_SYNC_CONFLICT_RECONCILIATION_organization_id_resolved_by_us~",
                schema: "integration",
                table: "SYNC_CONFLICT_RECONCILIATION",
                columns: new[] { "organization_id", "resolved_by_user_id" });

            // Enable and force PostgreSQL RLS on SYNC_CONFLICT_RECONCILIATION and apply least-privilege erp_app grants.
            migrationBuilder.Sql(RlsAndAuditProtectionSql.GenerateSyncAdminRlsSql());
            migrationBuilder.Sql(DatabaseRoleSecuritySql.GenerateAppRoleGrantsSql());
            // Refresh the BranchLocal purge function so TRUNCATE covers SYNC_CONFLICT_RECONCILIATION (FK to SYNC_INBOX).
            migrationBuilder.Sql(BranchLocalNodePurgeSql.CreateFunctionSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SYNC_CONFLICT_RECONCILIATION",
                schema: "integration");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_SYNC_INBOX_organization_id_operation_id",
                schema: "integration",
                table: "SYNC_INBOX");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SYNC_INBOX_processing_status",
                schema: "integration",
                table: "SYNC_INBOX");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SYNC_INBOX_processing_status",
                schema: "integration",
                table: "SYNC_INBOX",
                sql: "processing_status IN ('RECEIVED', 'APPLIED', 'CONFLICT', 'FAILED')");
        }
    }
}
