using System;
using Microsoft.EntityFrameworkCore.Migrations;
using PharmacyERP.Infrastructure.Persistence.Security;
using PharmacyERP.Infrastructure.Persistence.Triggers;

#nullable disable

namespace PharmacyERP.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Stage3PurchasingAndSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "purchasing");

            migrationBuilder.CreateTable(
                name: "SUPPLIER",
                schema: "purchasing",
                columns: table => new
                {
                    supplier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    supplier_code = table.Column<string>(type: "varchar(30)", maxLength: 30, nullable: false),
                    legal_name = table.Column<string>(type: "varchar(180)", maxLength: 180, nullable: false),
                    tax_registration_number = table.Column<string>(type: "varchar(60)", maxLength: 60, nullable: true),
                    contact_email = table.Column<string>(type: "varchar(254)", maxLength: 254, nullable: true),
                    phone = table.Column<string>(type: "varchar(30)", maxLength: 30, nullable: true),
                    default_lead_time_days = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    row_version = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    address_city = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    address_country_code = table.Column<string>(type: "char(2)", maxLength: 2, nullable: false),
                    address_line1 = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    address_line2 = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: true),
                    address_postal_code = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true),
                    address_region = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SUPPLIER", x => x.supplier_id);
                    table.UniqueConstraint("AK_SUPPLIER_organization_id_supplier_id", x => new { x.organization_id, x.supplier_id });
                    table.CheckConstraint("CK_SUPPLIER_default_lead_time_days", "default_lead_time_days >= 0");
                    table.ForeignKey(
                        name: "FK_SUPPLIER_ORGANIZATION_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "identity",
                        principalTable: "ORGANIZATION",
                        principalColumn: "organization_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PURCHASE_ORDER",
                schema: "purchasing",
                columns: table => new
                {
                    purchase_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    supplier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_by_employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    po_no = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "varchar(30)", maxLength: 30, nullable: false),
                    expected_on = table.Column<DateOnly>(type: "date", nullable: true),
                    currency_code = table.Column<string>(type: "char(3)", fixedLength: true, maxLength: 3, nullable: false),
                    subtotal = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    tax_total = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    additional_costs = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    total_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    paid_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    payment_status = table.Column<string>(type: "varchar(30)", maxLength: 30, nullable: false),
                    created_by_type = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    idempotency_key = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    ordered_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    row_version = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PURCHASE_ORDER", x => x.purchase_order_id);
                    table.UniqueConstraint("AK_PURCHASE_ORDER_organization_id_branch_id_purchase_order_id", x => new { x.organization_id, x.branch_id, x.purchase_order_id });
                    table.UniqueConstraint("AK_PURCHASE_ORDER_organization_id_purchase_order_id", x => new { x.organization_id, x.purchase_order_id });
                    table.UniqueConstraint("AK_PURCHASE_ORDER_organization_id_purchase_order_id_supplier_id", x => new { x.organization_id, x.purchase_order_id, x.supplier_id });
                    table.CheckConstraint("CK_PURCHASE_ORDER_amounts", "subtotal >= 0 AND tax_total >= 0 AND additional_costs >= 0 AND total_amount >= 0 AND paid_amount >= 0 AND paid_amount <= total_amount");
                    table.CheckConstraint("CK_PURCHASE_ORDER_created_by_type", "created_by_type IN ('USER', 'AI_ASSISTED')");
                    table.CheckConstraint("CK_PURCHASE_ORDER_payment_status", "payment_status IN ('UNPAID', 'PARTIALLY_PAID', 'PAID')");
                    table.CheckConstraint("CK_PURCHASE_ORDER_status", "status IN ('DRAFT', 'APPROVED', 'ORDERED', 'PARTIALLY_RECEIVED', 'RECEIVED', 'CLOSED', 'CANCELLED')");
                    table.ForeignKey(
                        name: "FK_PURCHASE_ORDER_BRANCH_organization_id_branch_id",
                        columns: x => new { x.organization_id, x.branch_id },
                        principalSchema: "identity",
                        principalTable: "BRANCH",
                        principalColumns: new[] { "organization_id", "branch_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PURCHASE_ORDER_EMPLOYEE_organization_id_created_by_employee~",
                        columns: x => new { x.organization_id, x.created_by_employee_id },
                        principalSchema: "identity",
                        principalTable: "EMPLOYEE",
                        principalColumns: new[] { "organization_id", "employee_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PURCHASE_ORDER_SUPPLIER_organization_id_supplier_id",
                        columns: x => new { x.organization_id, x.supplier_id },
                        principalSchema: "purchasing",
                        principalTable: "SUPPLIER",
                        principalColumns: new[] { "organization_id", "supplier_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "VENDOR_RETURN",
                schema: "purchasing",
                columns: table => new
                {
                    vendor_return_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    supplier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_by_employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    return_no = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    reason_code = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false),
                    note = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true),
                    idempotency_key = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    row_version = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VENDOR_RETURN", x => x.vendor_return_id);
                    table.UniqueConstraint("AK_VENDOR_RETURN_organization_id_branch_id_vendor_return_id", x => new { x.organization_id, x.branch_id, x.vendor_return_id });
                    table.UniqueConstraint("AK_VENDOR_RETURN_organization_id_vendor_return_id", x => new { x.organization_id, x.vendor_return_id });
                    table.UniqueConstraint("AK_VENDOR_RETURN_organization_id_vendor_return_id_branch_id", x => new { x.organization_id, x.vendor_return_id, x.branch_id });
                    table.CheckConstraint("CK_VENDOR_RETURN_status", "status IN ('DRAFT', 'POSTED', 'CANCELLED')");
                    table.ForeignKey(
                        name: "FK_VENDOR_RETURN_BRANCH_organization_id_branch_id",
                        columns: x => new { x.organization_id, x.branch_id },
                        principalSchema: "identity",
                        principalTable: "BRANCH",
                        principalColumns: new[] { "organization_id", "branch_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VENDOR_RETURN_EMPLOYEE_organization_id_created_by_employee_~",
                        columns: x => new { x.organization_id, x.created_by_employee_id },
                        principalSchema: "identity",
                        principalTable: "EMPLOYEE",
                        principalColumns: new[] { "organization_id", "employee_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VENDOR_RETURN_SUPPLIER_organization_id_supplier_id",
                        columns: x => new { x.organization_id, x.supplier_id },
                        principalSchema: "purchasing",
                        principalTable: "SUPPLIER",
                        principalColumns: new[] { "organization_id", "supplier_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PURCHASE_ORDER_LINE",
                schema: "purchasing",
                columns: table => new
                {
                    po_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purchase_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_uom_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entered_ordered_qty = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    conversion_snapshot = table.Column<decimal>(type: "numeric(18,6)", nullable: false),
                    ordered_qty_base = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    received_qty_base = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    rejected_qty_base = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    cancelled_qty_base = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    unit_cost_entered = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    unit_cost_base = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    discount_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    tax_rate_snapshot = table.Column<decimal>(type: "numeric(9,4)", nullable: false),
                    tax_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    line_total = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    allocated_additional_cost = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    min_remaining_shelf_days = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PURCHASE_ORDER_LINE", x => x.po_line_id);
                    table.UniqueConstraint("AK_PURCHASE_ORDER_LINE_organization_id_po_line_id_product_id", x => new { x.organization_id, x.po_line_id, x.product_id });
                    table.UniqueConstraint("AK_PURCHASE_ORDER_LINE_organization_id_purchase_order_id_po_li~", x => new { x.organization_id, x.purchase_order_id, x.po_line_id });
                    table.CheckConstraint("CK_PURCHASE_ORDER_LINE_min_shelf_days", "min_remaining_shelf_days >= 0");
                    table.CheckConstraint("CK_PURCHASE_ORDER_LINE_nonnegative_amounts", "unit_cost_entered >= 0 AND unit_cost_base >= 0 AND discount_amount >= 0 AND tax_amount >= 0 AND line_total >= 0 AND allocated_additional_cost >= 0");
                    table.CheckConstraint("CK_PURCHASE_ORDER_LINE_positive_quantities", "entered_ordered_qty > 0 AND conversion_snapshot > 0 AND ordered_qty_base > 0");
                    table.CheckConstraint("CK_PURCHASE_ORDER_LINE_progress_quantities", "received_qty_base >= 0 AND rejected_qty_base >= 0 AND cancelled_qty_base >= 0 AND received_qty_base + cancelled_qty_base <= ordered_qty_base");
                    table.CheckConstraint("CK_PURCHASE_ORDER_LINE_tax_rate_range", "tax_rate_snapshot >= 0 AND tax_rate_snapshot <= 1");
                    table.ForeignKey(
                        name: "FK_PURCHASE_ORDER_LINE_PRODUCT_UOM_organization_id_product_id_~",
                        columns: x => new { x.organization_id, x.product_id, x.product_uom_id },
                        principalSchema: "catalog",
                        principalTable: "PRODUCT_UOM",
                        principalColumns: new[] { "organization_id", "product_id", "product_uom_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PURCHASE_ORDER_LINE_PRODUCT_organization_id_product_id",
                        columns: x => new { x.organization_id, x.product_id },
                        principalSchema: "catalog",
                        principalTable: "PRODUCT",
                        principalColumns: new[] { "organization_id", "product_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PURCHASE_ORDER_LINE_PURCHASE_ORDER_organization_id_purchase~",
                        columns: x => new { x.organization_id, x.purchase_order_id },
                        principalSchema: "purchasing",
                        principalTable: "PURCHASE_ORDER",
                        principalColumns: new[] { "organization_id", "purchase_order_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SUPPLIER_PAYMENT",
                schema: "purchasing",
                columns: table => new
                {
                    supplier_payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    supplier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purchase_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recorded_by_employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    currency_code = table.Column<string>(type: "char(3)", fixedLength: true, maxLength: 3, nullable: false),
                    method = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    payment_reference = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true),
                    idempotency_key = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    paid_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    note = table.Column<string>(type: "varchar(250)", maxLength: 250, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SUPPLIER_PAYMENT", x => x.supplier_payment_id);
                    table.UniqueConstraint("AK_SUPPLIER_PAYMENT_organization_id_supplier_payment_id", x => new { x.organization_id, x.supplier_payment_id });
                    table.CheckConstraint("CK_SUPPLIER_PAYMENT_amount", "amount > 0");
                    table.CheckConstraint("CK_SUPPLIER_PAYMENT_method", "method IN ('CASH')");
                    table.ForeignKey(
                        name: "FK_SUPPLIER_PAYMENT_EMPLOYEE_organization_id_recorded_by_emplo~",
                        columns: x => new { x.organization_id, x.recorded_by_employee_id },
                        principalSchema: "identity",
                        principalTable: "EMPLOYEE",
                        principalColumns: new[] { "organization_id", "employee_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SUPPLIER_PAYMENT_PURCHASE_ORDER_organization_id_purchase_or~",
                        columns: x => new { x.organization_id, x.purchase_order_id, x.supplier_id },
                        principalSchema: "purchasing",
                        principalTable: "PURCHASE_ORDER",
                        principalColumns: new[] { "organization_id", "purchase_order_id", "supplier_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SUPPLIER_PAYMENT_SUPPLIER_organization_id_supplier_id",
                        columns: x => new { x.organization_id, x.supplier_id },
                        principalSchema: "purchasing",
                        principalTable: "SUPPLIER",
                        principalColumns: new[] { "organization_id", "supplier_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "VENDOR_RETURN_LINE",
                schema: "purchasing",
                columns: table => new
                {
                    vendor_return_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vendor_return_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purchase_order_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    batch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity_base = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    unit_cost_snapshot = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    reason_code = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VENDOR_RETURN_LINE", x => x.vendor_return_line_id);
                    table.UniqueConstraint("AK_VENDOR_RETURN_LINE_organization_id_vendor_return_line_id_br~", x => new { x.organization_id, x.vendor_return_line_id, x.branch_id, x.product_id, x.batch_id, x.location_id });
                    table.UniqueConstraint("AK_VENDOR_RETURN_LINE_organization_id_vendor_return_line_id_pr~", x => new { x.organization_id, x.vendor_return_line_id, x.product_id });
                    table.CheckConstraint("CK_VENDOR_RETURN_LINE_amounts", "quantity_base > 0 AND unit_cost_snapshot >= 0");
                    table.ForeignKey(
                        name: "FK_VENDOR_RETURN_LINE_INVENTORY_BATCH_organization_id_product_~",
                        columns: x => new { x.organization_id, x.product_id, x.batch_id },
                        principalSchema: "inventory",
                        principalTable: "INVENTORY_BATCH",
                        principalColumns: new[] { "organization_id", "product_id", "batch_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VENDOR_RETURN_LINE_INVENTORY_LOCATION_organization_id_branc~",
                        columns: x => new { x.organization_id, x.branch_id, x.location_id },
                        principalSchema: "inventory",
                        principalTable: "INVENTORY_LOCATION",
                        principalColumns: new[] { "organization_id", "branch_id", "location_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VENDOR_RETURN_LINE_PRODUCT_organization_id_product_id",
                        columns: x => new { x.organization_id, x.product_id },
                        principalSchema: "catalog",
                        principalTable: "PRODUCT",
                        principalColumns: new[] { "organization_id", "product_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VENDOR_RETURN_LINE_PURCHASE_ORDER_LINE_organization_id_purc~",
                        columns: x => new { x.organization_id, x.purchase_order_line_id, x.product_id },
                        principalSchema: "purchasing",
                        principalTable: "PURCHASE_ORDER_LINE",
                        principalColumns: new[] { "organization_id", "po_line_id", "product_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VENDOR_RETURN_LINE_VENDOR_RETURN_organization_id_vendor_ret~",
                        columns: x => new { x.organization_id, x.vendor_return_id, x.branch_id },
                        principalSchema: "purchasing",
                        principalTable: "VENDOR_RETURN",
                        principalColumns: new[] { "organization_id", "vendor_return_id", "branch_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_INVENTORY_TXN_LINE_organization_id_purchase_order_line_id_p~",
                schema: "inventory",
                table: "INVENTORY_TXN_LINE",
                columns: new[] { "organization_id", "purchase_order_line_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "IX_INVENTORY_TXN_LINE_organization_id_vendor_return_line_id_br~",
                schema: "inventory",
                table: "INVENTORY_TXN_LINE",
                columns: new[] { "organization_id", "vendor_return_line_id", "branch_id", "product_id", "batch_id", "location_id" });

            migrationBuilder.CreateIndex(
                name: "IX_INVENTORY_TXN_org_vendor_return_out",
                schema: "inventory",
                table: "INVENTORY_TXN",
                columns: new[] { "organization_id", "vendor_return_id" },
                unique: true,
                filter: "transaction_type = 'VENDOR_RETURN_OUT' AND vendor_return_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_INVENTORY_TXN_organization_id_branch_id_purchase_order_id",
                schema: "inventory",
                table: "INVENTORY_TXN",
                columns: new[] { "organization_id", "branch_id", "purchase_order_id" });

            migrationBuilder.CreateIndex(
                name: "IX_INVENTORY_TXN_organization_id_branch_id_vendor_return_id",
                schema: "inventory",
                table: "INVENTORY_TXN",
                columns: new[] { "organization_id", "branch_id", "vendor_return_id" });

            migrationBuilder.CreateIndex(
                name: "IX_PURCHASE_ORDER_organization_id_branch_id_status_created_at",
                schema: "purchasing",
                table: "PURCHASE_ORDER",
                columns: new[] { "organization_id", "branch_id", "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_PURCHASE_ORDER_organization_id_created_by_employee_id",
                schema: "purchasing",
                table: "PURCHASE_ORDER",
                columns: new[] { "organization_id", "created_by_employee_id" });

            migrationBuilder.CreateIndex(
                name: "IX_PURCHASE_ORDER_organization_id_idempotency_key",
                schema: "purchasing",
                table: "PURCHASE_ORDER",
                columns: new[] { "organization_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PURCHASE_ORDER_organization_id_po_no",
                schema: "purchasing",
                table: "PURCHASE_ORDER",
                columns: new[] { "organization_id", "po_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PURCHASE_ORDER_organization_id_supplier_id_status",
                schema: "purchasing",
                table: "PURCHASE_ORDER",
                columns: new[] { "organization_id", "supplier_id", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_PURCHASE_ORDER_organization_id_updated_at_purchase_order_id",
                schema: "purchasing",
                table: "PURCHASE_ORDER",
                columns: new[] { "organization_id", "updated_at", "purchase_order_id" });

            migrationBuilder.CreateIndex(
                name: "IX_PURCHASE_ORDER_LINE_organization_id_product_id_product_uom_~",
                schema: "purchasing",
                table: "PURCHASE_ORDER_LINE",
                columns: new[] { "organization_id", "product_id", "product_uom_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SUPPLIER_organization_id_is_active_legal_name",
                schema: "purchasing",
                table: "SUPPLIER",
                columns: new[] { "organization_id", "is_active", "legal_name" });

            migrationBuilder.CreateIndex(
                name: "IX_SUPPLIER_organization_id_supplier_code",
                schema: "purchasing",
                table: "SUPPLIER",
                columns: new[] { "organization_id", "supplier_code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SUPPLIER_organization_id_tax_registration_number",
                schema: "purchasing",
                table: "SUPPLIER",
                columns: new[] { "organization_id", "tax_registration_number" },
                unique: true,
                filter: "tax_registration_number IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SUPPLIER_PAYMENT_organization_id_idempotency_key",
                schema: "purchasing",
                table: "SUPPLIER_PAYMENT",
                columns: new[] { "organization_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SUPPLIER_PAYMENT_organization_id_purchase_order_id_paid_at",
                schema: "purchasing",
                table: "SUPPLIER_PAYMENT",
                columns: new[] { "organization_id", "purchase_order_id", "paid_at" });

            migrationBuilder.CreateIndex(
                name: "IX_SUPPLIER_PAYMENT_organization_id_purchase_order_id_supplier~",
                schema: "purchasing",
                table: "SUPPLIER_PAYMENT",
                columns: new[] { "organization_id", "purchase_order_id", "supplier_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SUPPLIER_PAYMENT_organization_id_recorded_by_employee_id",
                schema: "purchasing",
                table: "SUPPLIER_PAYMENT",
                columns: new[] { "organization_id", "recorded_by_employee_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SUPPLIER_PAYMENT_organization_id_supplier_id_paid_at",
                schema: "purchasing",
                table: "SUPPLIER_PAYMENT",
                columns: new[] { "organization_id", "supplier_id", "paid_at" });

            migrationBuilder.CreateIndex(
                name: "IX_VENDOR_RETURN_organization_id_branch_id_idempotency_key",
                schema: "purchasing",
                table: "VENDOR_RETURN",
                columns: new[] { "organization_id", "branch_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VENDOR_RETURN_organization_id_branch_id_return_no",
                schema: "purchasing",
                table: "VENDOR_RETURN",
                columns: new[] { "organization_id", "branch_id", "return_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VENDOR_RETURN_organization_id_branch_id_status_created_at",
                schema: "purchasing",
                table: "VENDOR_RETURN",
                columns: new[] { "organization_id", "branch_id", "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_VENDOR_RETURN_organization_id_created_by_employee_id",
                schema: "purchasing",
                table: "VENDOR_RETURN",
                columns: new[] { "organization_id", "created_by_employee_id" });

            migrationBuilder.CreateIndex(
                name: "IX_VENDOR_RETURN_organization_id_supplier_id_created_at",
                schema: "purchasing",
                table: "VENDOR_RETURN",
                columns: new[] { "organization_id", "supplier_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_VENDOR_RETURN_LINE_organization_id_branch_id_location_id",
                schema: "purchasing",
                table: "VENDOR_RETURN_LINE",
                columns: new[] { "organization_id", "branch_id", "location_id" });

            migrationBuilder.CreateIndex(
                name: "IX_VENDOR_RETURN_LINE_organization_id_product_id_batch_id",
                schema: "purchasing",
                table: "VENDOR_RETURN_LINE",
                columns: new[] { "organization_id", "product_id", "batch_id" });

            migrationBuilder.CreateIndex(
                name: "IX_VENDOR_RETURN_LINE_organization_id_purchase_order_line_id_p~",
                schema: "purchasing",
                table: "VENDOR_RETURN_LINE",
                columns: new[] { "organization_id", "purchase_order_line_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "IX_VENDOR_RETURN_LINE_organization_id_vendor_return_id_branch_~",
                schema: "purchasing",
                table: "VENDOR_RETURN_LINE",
                columns: new[] { "organization_id", "vendor_return_id", "branch_id" });

            migrationBuilder.AddForeignKey(
                name: "FK_INVENTORY_TXN_PURCHASE_ORDER_organization_id_branch_id_purc~",
                schema: "inventory",
                table: "INVENTORY_TXN",
                columns: new[] { "organization_id", "branch_id", "purchase_order_id" },
                principalSchema: "purchasing",
                principalTable: "PURCHASE_ORDER",
                principalColumns: new[] { "organization_id", "branch_id", "purchase_order_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_INVENTORY_TXN_VENDOR_RETURN_organization_id_branch_id_vendo~",
                schema: "inventory",
                table: "INVENTORY_TXN",
                columns: new[] { "organization_id", "branch_id", "vendor_return_id" },
                principalSchema: "purchasing",
                principalTable: "VENDOR_RETURN",
                principalColumns: new[] { "organization_id", "branch_id", "vendor_return_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_INVENTORY_TXN_LINE_PURCHASE_ORDER_LINE_organization_id_purc~",
                schema: "inventory",
                table: "INVENTORY_TXN_LINE",
                columns: new[] { "organization_id", "purchase_order_line_id", "product_id" },
                principalSchema: "purchasing",
                principalTable: "PURCHASE_ORDER_LINE",
                principalColumns: new[] { "organization_id", "po_line_id", "product_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_INVENTORY_TXN_LINE_VENDOR_RETURN_LINE_organization_id_vendo~",
                schema: "inventory",
                table: "INVENTORY_TXN_LINE",
                columns: new[] { "organization_id", "vendor_return_line_id", "branch_id", "product_id", "batch_id", "location_id" },
                principalSchema: "purchasing",
                principalTable: "VENDOR_RETURN_LINE",
                principalColumns: new[] { "organization_id", "vendor_return_line_id", "branch_id", "product_id", "batch_id", "location_id" },
                onDelete: ReferentialAction.Restrict);

            // Stage 3 PostgreSQL RLS (6 new tenant-bound purchasing tables), supplier payment & vendor return
            // immutability + deferred source-ownership triggers, and erp_app least-privilege grants.
            migrationBuilder.Sql(RlsAndAuditProtectionSql.GenerateStage3RlsSql());
            migrationBuilder.Sql(PurchasingImmutabilityAndSourceConstraintSql.CreateFunctionsAndTriggersSql);
            migrationBuilder.Sql(DatabaseRoleSecuritySql.GenerateAppRoleGrantsSql());
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(PurchasingImmutabilityAndSourceConstraintSql.DropFunctionsAndTriggersSql);

            migrationBuilder.DropForeignKey(
                name: "FK_INVENTORY_TXN_PURCHASE_ORDER_organization_id_branch_id_purc~",
                schema: "inventory",
                table: "INVENTORY_TXN");

            migrationBuilder.DropForeignKey(
                name: "FK_INVENTORY_TXN_VENDOR_RETURN_organization_id_branch_id_vendo~",
                schema: "inventory",
                table: "INVENTORY_TXN");

            migrationBuilder.DropForeignKey(
                name: "FK_INVENTORY_TXN_LINE_PURCHASE_ORDER_LINE_organization_id_purc~",
                schema: "inventory",
                table: "INVENTORY_TXN_LINE");

            migrationBuilder.DropForeignKey(
                name: "FK_INVENTORY_TXN_LINE_VENDOR_RETURN_LINE_organization_id_vendo~",
                schema: "inventory",
                table: "INVENTORY_TXN_LINE");

            migrationBuilder.DropTable(
                name: "SUPPLIER_PAYMENT",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "VENDOR_RETURN_LINE",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "PURCHASE_ORDER_LINE",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "VENDOR_RETURN",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "PURCHASE_ORDER",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "SUPPLIER",
                schema: "purchasing");

            migrationBuilder.DropIndex(
                name: "IX_INVENTORY_TXN_LINE_organization_id_purchase_order_line_id_p~",
                schema: "inventory",
                table: "INVENTORY_TXN_LINE");

            migrationBuilder.DropIndex(
                name: "IX_INVENTORY_TXN_LINE_organization_id_vendor_return_line_id_br~",
                schema: "inventory",
                table: "INVENTORY_TXN_LINE");

            migrationBuilder.DropIndex(
                name: "IX_INVENTORY_TXN_org_vendor_return_out",
                schema: "inventory",
                table: "INVENTORY_TXN");

            migrationBuilder.DropIndex(
                name: "IX_INVENTORY_TXN_organization_id_branch_id_purchase_order_id",
                schema: "inventory",
                table: "INVENTORY_TXN");

            migrationBuilder.DropIndex(
                name: "IX_INVENTORY_TXN_organization_id_branch_id_vendor_return_id",
                schema: "inventory",
                table: "INVENTORY_TXN");
        }
    }
}
