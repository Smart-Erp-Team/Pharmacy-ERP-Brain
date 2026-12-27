using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PharmacyERP.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSyncHardeningCredentialRefreshAndCausalParking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SYNC_OUTBOX_pending_org_branch_seq",
                schema: "integration",
                table: "SYNC_OUTBOX");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SYNC_INBOX_processing_status",
                schema: "integration",
                table: "SYNC_INBOX");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "parked_at",
                schema: "integration",
                table: "SYNC_OUTBOX",
                type: "timestamptz",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "auto_parked",
                schema: "integration",
                table: "SYNC_INBOX",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string[]>(
                name: "dependency_keys",
                schema: "integration",
                table: "SYNC_INBOX",
                type: "text[]",
                nullable: false,
                defaultValueSql: "ARRAY[]::text[]");

            migrationBuilder.AddColumn<bool>(
                name: "is_dependency_opaque",
                schema: "integration",
                table: "SYNC_INBOX",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "parked_at",
                schema: "integration",
                table: "SYNC_INBOX",
                type: "timestamptz",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "previous_runtime_credential_expires_at",
                schema: "identity",
                table: "BRANCH_ENROLLMENT",
                type: "timestamptz",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "previous_runtime_credential_hash",
                schema: "identity",
                table: "BRANCH_ENROLLMENT",
                type: "bytea",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SYNC_OUTBOX_pending_org_branch_seq",
                schema: "integration",
                table: "SYNC_OUTBOX",
                columns: new[] { "organization_id", "branch_id", "branch_sequence" },
                filter: "synced_at IS NULL AND parked_at IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SYNC_OUTBOX_parked_not_synced",
                schema: "integration",
                table: "SYNC_OUTBOX",
                sql: "NOT (synced_at IS NOT NULL AND parked_at IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_SYNC_INBOX_dependency_keys",
                schema: "integration",
                table: "SYNC_INBOX",
                column: "dependency_keys")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "IX_SYNC_INBOX_org_branch_parked",
                schema: "integration",
                table: "SYNC_INBOX",
                columns: new[] { "organization_id", "branch_id", "branch_sequence" },
                filter: "processing_status IN ('CONFLICT', 'PARKED', 'FAILED')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SYNC_INBOX_processing_status",
                schema: "integration",
                table: "SYNC_INBOX",
                sql: "processing_status IN ('RECEIVED', 'APPLIED', 'CONFLICT', 'FAILED', 'DISCARDED', 'PARKED')");

            migrationBuilder.CreateIndex(
                name: "IX_BRANCH_ENROLLMENT_previous_runtime_credential_hash",
                schema: "identity",
                table: "BRANCH_ENROLLMENT",
                column: "previous_runtime_credential_hash",
                unique: true,
                filter: "previous_runtime_credential_hash IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BRANCH_ENROLLMENT_previous_credential_consistency",
                schema: "identity",
                table: "BRANCH_ENROLLMENT",
                sql: "(previous_runtime_credential_hash IS NULL) = (previous_runtime_credential_expires_at IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SYNC_OUTBOX_pending_org_branch_seq",
                schema: "integration",
                table: "SYNC_OUTBOX");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SYNC_OUTBOX_parked_not_synced",
                schema: "integration",
                table: "SYNC_OUTBOX");

            migrationBuilder.DropIndex(
                name: "IX_SYNC_INBOX_dependency_keys",
                schema: "integration",
                table: "SYNC_INBOX");

            migrationBuilder.DropIndex(
                name: "IX_SYNC_INBOX_org_branch_parked",
                schema: "integration",
                table: "SYNC_INBOX");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SYNC_INBOX_processing_status",
                schema: "integration",
                table: "SYNC_INBOX");

            migrationBuilder.DropIndex(
                name: "IX_BRANCH_ENROLLMENT_previous_runtime_credential_hash",
                schema: "identity",
                table: "BRANCH_ENROLLMENT");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BRANCH_ENROLLMENT_previous_credential_consistency",
                schema: "identity",
                table: "BRANCH_ENROLLMENT");

            migrationBuilder.DropColumn(
                name: "parked_at",
                schema: "integration",
                table: "SYNC_OUTBOX");

            migrationBuilder.DropColumn(
                name: "auto_parked",
                schema: "integration",
                table: "SYNC_INBOX");

            migrationBuilder.DropColumn(
                name: "dependency_keys",
                schema: "integration",
                table: "SYNC_INBOX");

            migrationBuilder.DropColumn(
                name: "is_dependency_opaque",
                schema: "integration",
                table: "SYNC_INBOX");

            migrationBuilder.DropColumn(
                name: "parked_at",
                schema: "integration",
                table: "SYNC_INBOX");

            migrationBuilder.DropColumn(
                name: "previous_runtime_credential_expires_at",
                schema: "identity",
                table: "BRANCH_ENROLLMENT");

            migrationBuilder.DropColumn(
                name: "previous_runtime_credential_hash",
                schema: "identity",
                table: "BRANCH_ENROLLMENT");

            migrationBuilder.CreateIndex(
                name: "IX_SYNC_OUTBOX_pending_org_branch_seq",
                schema: "integration",
                table: "SYNC_OUTBOX",
                columns: new[] { "organization_id", "branch_id", "branch_sequence" },
                filter: "synced_at IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SYNC_INBOX_processing_status",
                schema: "integration",
                table: "SYNC_INBOX",
                sql: "processing_status IN ('RECEIVED', 'APPLIED', 'CONFLICT', 'FAILED', 'DISCARDED')");
        }
    }
}
