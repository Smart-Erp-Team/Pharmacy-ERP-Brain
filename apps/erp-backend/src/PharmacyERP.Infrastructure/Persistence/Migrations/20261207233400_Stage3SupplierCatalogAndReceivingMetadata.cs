using System;
using Microsoft.EntityFrameworkCore.Migrations;
using PharmacyERP.Infrastructure.Persistence.Security;
using PharmacyERP.Infrastructure.Persistence.Triggers;

#nullable disable

namespace PharmacyERP.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Stage3SupplierCatalogAndReceivingMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "supplier_invoice_no",
                schema: "inventory",
                table: "INVENTORY_TXN",
                type: "varchar(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SUPPLIER_PRODUCT",
                schema: "purchasing",
                columns: table => new
                {
                    supplier_product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    supplier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    default_product_uom_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_cost_entered = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    last_purchased_unit_cost = table.Column<decimal>(type: "numeric(18,4)", nullable: true),
                    last_purchased_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    supplier_sku = table.Column<string>(type: "varchar(60)", maxLength: 60, nullable: true),
                    lead_time_days_override = table.Column<int>(type: "integer", nullable: true),
                    is_preferred = table.Column<bool>(type: "boolean", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    row_version = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SUPPLIER_PRODUCT", x => x.supplier_product_id);
                    table.CheckConstraint("CK_SUPPLIER_PRODUCT_last_purchased_unit_cost", "last_purchased_unit_cost IS NULL OR last_purchased_unit_cost >= 0");
                    table.CheckConstraint("CK_SUPPLIER_PRODUCT_lead_time_days_override", "lead_time_days_override IS NULL OR lead_time_days_override >= 0");
                    table.CheckConstraint("CK_SUPPLIER_PRODUCT_unit_cost_entered", "unit_cost_entered >= 0");
                    table.ForeignKey(
                        name: "FK_SUPPLIER_PRODUCT_PRODUCT_UOM_organization_id_product_id_def~",
                        columns: x => new { x.organization_id, x.product_id, x.default_product_uom_id },
                        principalSchema: "catalog",
                        principalTable: "PRODUCT_UOM",
                        principalColumns: new[] { "organization_id", "product_id", "product_uom_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SUPPLIER_PRODUCT_PRODUCT_organization_id_product_id",
                        columns: x => new { x.organization_id, x.product_id },
                        principalSchema: "catalog",
                        principalTable: "PRODUCT",
                        principalColumns: new[] { "organization_id", "product_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SUPPLIER_PRODUCT_SUPPLIER_organization_id_supplier_id",
                        columns: x => new { x.organization_id, x.supplier_id },
                        principalSchema: "purchasing",
                        principalTable: "SUPPLIER",
                        principalColumns: new[] { "organization_id", "supplier_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SUPPLIER_PRODUCT_organization_id_product_id_default_product~",
                schema: "purchasing",
                table: "SUPPLIER_PRODUCT",
                columns: new[] { "organization_id", "product_id", "default_product_uom_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SUPPLIER_PRODUCT_organization_id_product_id_is_active_is_pr~",
                schema: "purchasing",
                table: "SUPPLIER_PRODUCT",
                columns: new[] { "organization_id", "product_id", "is_active", "is_preferred" });

            migrationBuilder.CreateIndex(
                name: "IX_SUPPLIER_PRODUCT_organization_id_supplier_id_product_id",
                schema: "purchasing",
                table: "SUPPLIER_PRODUCT",
                columns: new[] { "organization_id", "supplier_id", "product_id" },
                unique: true);

            // Enable and force PostgreSQL RLS on SUPPLIER_PRODUCT and apply least-privilege erp_app grants.
            migrationBuilder.Sql(RlsAndAuditProtectionSql.GenerateEnableRlsSql("purchasing", "SUPPLIER_PRODUCT"));
            migrationBuilder.Sql(DatabaseRoleSecuritySql.GenerateAppRoleGrantsSql());
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SUPPLIER_PRODUCT",
                schema: "purchasing");

            migrationBuilder.DropColumn(
                name: "supplier_invoice_no",
                schema: "inventory",
                table: "INVENTORY_TXN");
        }
    }
}
