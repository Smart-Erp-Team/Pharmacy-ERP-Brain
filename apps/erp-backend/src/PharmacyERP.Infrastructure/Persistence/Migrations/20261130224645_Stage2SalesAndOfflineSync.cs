using System;
using Microsoft.EntityFrameworkCore.Migrations;
using PharmacyERP.Infrastructure.Persistence.Security;
using PharmacyERP.Infrastructure.Persistence.Triggers;

#nullable disable

namespace PharmacyERP.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Stage2SalesAndOfflineSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "sales");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "runtime_credential_expires_at",
                schema: "identity",
                table: "BRANCH_ENROLLMENT",
                type: "timestamptz",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "runtime_credential_hash",
                schema: "identity",
                table: "BRANCH_ENROLLMENT",
                type: "bytea",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SALES_ORDER",
                schema: "sales",
                columns: table => new
                {
                    sales_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_by_employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_no = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false),
                    channel = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    order_status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    currency_code = table.Column<string>(type: "char(3)", fixedLength: true, maxLength: 3, nullable: false),
                    idempotency_key = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SALES_ORDER", x => x.sales_order_id);
                    table.UniqueConstraint("AK_SALES_ORDER_organization_id_branch_id_sales_order_id", x => new { x.organization_id, x.branch_id, x.sales_order_id });
                    table.UniqueConstraint("AK_SALES_ORDER_organization_id_sales_order_id", x => new { x.organization_id, x.sales_order_id });
                    table.CheckConstraint("CK_SALES_ORDER_channel", "channel IN ('POS')");
                    table.CheckConstraint("CK_SALES_ORDER_status", "order_status IN ('DRAFT', 'COMPLETED', 'CANCELLED')");
                    table.ForeignKey(
                        name: "FK_SALES_ORDER_BRANCH_organization_id_branch_id",
                        columns: x => new { x.organization_id, x.branch_id },
                        principalSchema: "identity",
                        principalTable: "BRANCH",
                        principalColumns: new[] { "organization_id", "branch_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SALES_ORDER_EMPLOYEE_organization_id_created_by_employee_id",
                        columns: x => new { x.organization_id, x.created_by_employee_id },
                        principalSchema: "identity",
                        principalTable: "EMPLOYEE",
                        principalColumns: new[] { "organization_id", "employee_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SYNC_BRANCH_CURSOR",
                schema: "integration",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    last_issued_sequence = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    last_applied_sequence = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    last_applied_cloud_cursor = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: false, defaultValue: "")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SYNC_BRANCH_CURSOR", x => new { x.organization_id, x.branch_id });
                    table.CheckConstraint("CK_SYNC_BRANCH_CURSOR_nonnegative", "last_issued_sequence >= 0 AND last_applied_sequence >= 0");
                    table.ForeignKey(
                        name: "FK_SYNC_BRANCH_CURSOR_BRANCH_organization_id_branch_id",
                        columns: x => new { x.organization_id, x.branch_id },
                        principalSchema: "identity",
                        principalTable: "BRANCH",
                        principalColumns: new[] { "organization_id", "branch_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SYNC_INBOX",
                schema: "integration",
                columns: table => new
                {
                    operation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    processing_status = table.Column<string>(type: "varchar(30)", maxLength: 30, nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    branch_sequence = table.Column<long>(type: "bigint", nullable: false),
                    payload_version = table.Column<int>(type: "integer", nullable: false),
                    payload_hash = table.Column<string>(type: "char(64)", fixedLength: true, maxLength: 64, nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    result_code = table.Column<string>(type: "varchar(30)", maxLength: 30, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SYNC_INBOX", x => x.operation_id);
                    table.CheckConstraint("CK_SYNC_INBOX_processing_status", "processing_status IN ('RECEIVED', 'APPLIED', 'CONFLICT', 'FAILED')");
                    table.CheckConstraint("CK_SYNC_INBOX_result_code", "result_code IS NULL OR result_code IN ('APPLIED', 'CONFLICT', 'FAILED')");
                    table.CheckConstraint("CK_SYNC_INBOX_sequence_and_version", "branch_sequence > 0 AND payload_version > 0");
                    table.ForeignKey(
                        name: "FK_SYNC_INBOX_BRANCH_organization_id_branch_id",
                        columns: x => new { x.organization_id, x.branch_id },
                        principalSchema: "identity",
                        principalTable: "BRANCH",
                        principalColumns: new[] { "organization_id", "branch_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SYNC_OUTBOX",
                schema: "integration",
                columns: table => new
                {
                    operation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    operation_type = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: false),
                    aggregate_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_sequence = table.Column<long>(type: "bigint", nullable: false),
                    payload_version = table.Column<int>(type: "integer", nullable: false),
                    payload_hash = table.Column<string>(type: "char(64)", fixedLength: true, maxLength: 64, nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    synced_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    retry_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    last_error = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SYNC_OUTBOX", x => x.operation_id);
                    table.CheckConstraint("CK_SYNC_OUTBOX_operation_type", "operation_type IN ('COMPLETE_SALES_ORDER', 'POST_SALES_RETURN', 'POST_INVENTORY_ADJUSTMENT', 'RECEIVE_PURCHASE_ORDER', 'CANCEL_REMAINING_PURCHASE_ORDER', 'POST_VENDOR_RETURN')");
                    table.CheckConstraint("CK_SYNC_OUTBOX_sequence_and_retry", "branch_sequence > 0 AND payload_version > 0 AND retry_count >= 0");
                    table.ForeignKey(
                        name: "FK_SYNC_OUTBOX_BRANCH_organization_id_branch_id",
                        columns: x => new { x.organization_id, x.branch_id },
                        principalSchema: "identity",
                        principalTable: "BRANCH",
                        principalColumns: new[] { "organization_id", "branch_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SALES_INVOICE",
                schema: "sales",
                columns: table => new
                {
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sales_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_no = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    currency_code = table.Column<string>(type: "char(3)", fixedLength: true, maxLength: 3, nullable: false),
                    subtotal = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    discount_total = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    tax_total = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    grand_total = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    paid_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    refunded_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    payment_status = table.Column<string>(type: "varchar(30)", maxLength: 30, nullable: false),
                    issued_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SALES_INVOICE", x => x.invoice_id);
                    table.UniqueConstraint("AK_SALES_INVOICE_organization_id_branch_id_invoice_id", x => new { x.organization_id, x.branch_id, x.invoice_id });
                    table.UniqueConstraint("AK_SALES_INVOICE_organization_id_invoice_id", x => new { x.organization_id, x.invoice_id });
                    table.CheckConstraint("CK_SALES_INVOICE_amounts", "subtotal >= 0 AND discount_total >= 0 AND tax_total >= 0 AND grand_total >= 0 AND paid_amount >= 0 AND refunded_amount >= 0 AND refunded_amount <= paid_amount");
                    table.CheckConstraint("CK_SALES_INVOICE_payment_status", "payment_status IN ('PAID', 'PARTIALLY_REFUNDED', 'REFUNDED')");
                    table.CheckConstraint("CK_SALES_INVOICE_status", "status IN ('ISSUED')");
                    table.ForeignKey(
                        name: "FK_SALES_INVOICE_BRANCH_organization_id_branch_id",
                        columns: x => new { x.organization_id, x.branch_id },
                        principalSchema: "identity",
                        principalTable: "BRANCH",
                        principalColumns: new[] { "organization_id", "branch_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SALES_INVOICE_SALES_ORDER_organization_id_branch_id_sales_o~",
                        columns: x => new { x.organization_id, x.branch_id, x.sales_order_id },
                        principalSchema: "sales",
                        principalTable: "SALES_ORDER",
                        principalColumns: new[] { "organization_id", "branch_id", "sales_order_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SALES_ORDER_LINE",
                schema: "sales",
                columns: table => new
                {
                    order_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sales_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_uom_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entered_qty = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    conversion_snapshot = table.Column<decimal>(type: "numeric(18,6)", nullable: false),
                    quantity_base = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    unit_price_snapshot = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    discount_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    tax_rate_snapshot = table.Column<decimal>(type: "numeric(9,4)", nullable: false),
                    tax_amount_snapshot = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    line_total = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SALES_ORDER_LINE", x => x.order_line_id);
                    table.UniqueConstraint("AK_SALES_ORDER_LINE_organization_id_order_line_id_product_id", x => new { x.organization_id, x.order_line_id, x.product_id });
                    table.CheckConstraint("CK_SALES_ORDER_LINE_nonnegative_amounts", "unit_price_snapshot >= 0 AND discount_amount >= 0 AND tax_amount_snapshot >= 0 AND line_total >= 0");
                    table.CheckConstraint("CK_SALES_ORDER_LINE_positive_quantities", "entered_qty > 0 AND conversion_snapshot > 0 AND quantity_base > 0");
                    table.CheckConstraint("CK_SALES_ORDER_LINE_tax_rate_range", "tax_rate_snapshot >= 0 AND tax_rate_snapshot <= 1");
                    table.ForeignKey(
                        name: "FK_SALES_ORDER_LINE_PRODUCT_UOM_organization_id_product_id_pro~",
                        columns: x => new { x.organization_id, x.product_id, x.product_uom_id },
                        principalSchema: "catalog",
                        principalTable: "PRODUCT_UOM",
                        principalColumns: new[] { "organization_id", "product_id", "product_uom_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SALES_ORDER_LINE_PRODUCT_organization_id_product_id",
                        columns: x => new { x.organization_id, x.product_id },
                        principalSchema: "catalog",
                        principalTable: "PRODUCT",
                        principalColumns: new[] { "organization_id", "product_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SALES_ORDER_LINE_SALES_ORDER_organization_id_sales_order_id",
                        columns: x => new { x.organization_id, x.sales_order_id },
                        principalSchema: "sales",
                        principalTable: "SALES_ORDER",
                        principalColumns: new[] { "organization_id", "sales_order_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SALES_PAYMENT",
                schema: "sales",
                columns: table => new
                {
                    payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    received_by_employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount_due = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    cash_tendered_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    change_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    method = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    idempotency_key = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    paid_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    note = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SALES_PAYMENT", x => x.payment_id);
                    table.UniqueConstraint("AK_SALES_PAYMENT_organization_id_payment_id", x => new { x.organization_id, x.payment_id });
                    table.CheckConstraint("CK_SALES_PAYMENT_amounts", "amount_due > 0 AND cash_tendered_amount >= amount_due AND change_amount = cash_tendered_amount - amount_due");
                    table.CheckConstraint("CK_SALES_PAYMENT_method", "method IN ('CASH')");
                    table.ForeignKey(
                        name: "FK_SALES_PAYMENT_EMPLOYEE_organization_id_received_by_employee~",
                        columns: x => new { x.organization_id, x.received_by_employee_id },
                        principalSchema: "identity",
                        principalTable: "EMPLOYEE",
                        principalColumns: new[] { "organization_id", "employee_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SALES_PAYMENT_SALES_INVOICE_organization_id_branch_id_invoi~",
                        columns: x => new { x.organization_id, x.branch_id, x.invoice_id },
                        principalSchema: "sales",
                        principalTable: "SALES_INVOICE",
                        principalColumns: new[] { "organization_id", "branch_id", "invoice_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SALES_RETURN",
                schema: "sales",
                columns: table => new
                {
                    return_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    received_by_employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    approved_by_employee_id = table.Column<Guid>(type: "uuid", nullable: true),
                    return_no = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    reason_code = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false),
                    refund_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    refund_status = table.Column<string>(type: "varchar(30)", maxLength: 30, nullable: false),
                    idempotency_key = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SALES_RETURN", x => x.return_id);
                    table.UniqueConstraint("AK_SALES_RETURN_organization_id_branch_id_return_id", x => new { x.organization_id, x.branch_id, x.return_id });
                    table.UniqueConstraint("AK_SALES_RETURN_organization_id_return_id_branch_id_invoice_id", x => new { x.organization_id, x.return_id, x.branch_id, x.invoice_id });
                    table.CheckConstraint("CK_SALES_RETURN_distinct_approver", "approved_by_employee_id IS NULL OR approved_by_employee_id <> received_by_employee_id");
                    table.CheckConstraint("CK_SALES_RETURN_refund_amount", "refund_amount >= 0");
                    table.CheckConstraint("CK_SALES_RETURN_refund_status", "refund_status IN ('NOT_REFUNDED', 'PARTIALLY_REFUNDED', 'REFUNDED')");
                    table.CheckConstraint("CK_SALES_RETURN_status", "status IN ('DRAFT', 'POSTED', 'CANCELLED')");
                    table.ForeignKey(
                        name: "FK_SALES_RETURN_EMPLOYEE_organization_id_approved_by_employee_~",
                        columns: x => new { x.organization_id, x.approved_by_employee_id },
                        principalSchema: "identity",
                        principalTable: "EMPLOYEE",
                        principalColumns: new[] { "organization_id", "employee_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SALES_RETURN_EMPLOYEE_organization_id_received_by_employee_~",
                        columns: x => new { x.organization_id, x.received_by_employee_id },
                        principalSchema: "identity",
                        principalTable: "EMPLOYEE",
                        principalColumns: new[] { "organization_id", "employee_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SALES_RETURN_SALES_INVOICE_organization_id_branch_id_invoic~",
                        columns: x => new { x.organization_id, x.branch_id, x.invoice_id },
                        principalSchema: "sales",
                        principalTable: "SALES_INVOICE",
                        principalColumns: new[] { "organization_id", "branch_id", "invoice_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SALES_INVOICE_LINE",
                schema: "sales",
                columns: table => new
                {
                    invoice_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_order_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_uom_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entered_qty = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    conversion_snapshot = table.Column<decimal>(type: "numeric(18,6)", nullable: false),
                    quantity_base = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    unit_price_snapshot = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    discount_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    tax_rate_snapshot = table.Column<decimal>(type: "numeric(9,4)", nullable: false),
                    tax_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    net_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    line_total = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    unit_cost_snapshot = table.Column<decimal>(type: "numeric(18,4)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SALES_INVOICE_LINE", x => x.invoice_line_id);
                    table.UniqueConstraint("AK_SALES_INVOICE_LINE_organization_id_invoice_id_invoice_line_~", x => new { x.organization_id, x.invoice_id, x.invoice_line_id, x.product_id });
                    table.CheckConstraint("CK_SALES_INVOICE_LINE_nonnegative_amounts", "unit_price_snapshot >= 0 AND discount_amount >= 0 AND tax_amount >= 0 AND net_amount >= 0 AND unit_cost_snapshot >= 0");
                    table.CheckConstraint("CK_SALES_INVOICE_LINE_positive_quantities", "entered_qty > 0 AND conversion_snapshot > 0 AND quantity_base > 0");
                    table.CheckConstraint("CK_SALES_INVOICE_LINE_tax_rate_range", "tax_rate_snapshot >= 0 AND tax_rate_snapshot <= 1");
                    table.CheckConstraint("CK_SALES_INVOICE_LINE_total_math", "line_total = net_amount + tax_amount");
                    table.ForeignKey(
                        name: "FK_SALES_INVOICE_LINE_PRODUCT_UOM_organization_id_product_id_p~",
                        columns: x => new { x.organization_id, x.product_id, x.product_uom_id },
                        principalSchema: "catalog",
                        principalTable: "PRODUCT_UOM",
                        principalColumns: new[] { "organization_id", "product_id", "product_uom_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SALES_INVOICE_LINE_SALES_INVOICE_organization_id_invoice_id",
                        columns: x => new { x.organization_id, x.invoice_id },
                        principalSchema: "sales",
                        principalTable: "SALES_INVOICE",
                        principalColumns: new[] { "organization_id", "invoice_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SALES_INVOICE_LINE_SALES_ORDER_LINE_organization_id_source_~",
                        columns: x => new { x.organization_id, x.source_order_line_id, x.product_id },
                        principalSchema: "sales",
                        principalTable: "SALES_ORDER_LINE",
                        principalColumns: new[] { "organization_id", "order_line_id", "product_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SALES_REFUND",
                schema: "sales",
                columns: table => new
                {
                    refund_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sales_return_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    processed_by_employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    method = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    idempotency_key = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    refunded_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SALES_REFUND", x => x.refund_id);
                    table.UniqueConstraint("AK_SALES_REFUND_organization_id_refund_id", x => new { x.organization_id, x.refund_id });
                    table.CheckConstraint("CK_SALES_REFUND_amount", "amount > 0");
                    table.CheckConstraint("CK_SALES_REFUND_method", "method IN ('CASH')");
                    table.ForeignKey(
                        name: "FK_SALES_REFUND_EMPLOYEE_organization_id_processed_by_employee~",
                        columns: x => new { x.organization_id, x.processed_by_employee_id },
                        principalSchema: "identity",
                        principalTable: "EMPLOYEE",
                        principalColumns: new[] { "organization_id", "employee_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SALES_REFUND_SALES_INVOICE_organization_id_branch_id_invoic~",
                        columns: x => new { x.organization_id, x.branch_id, x.invoice_id },
                        principalSchema: "sales",
                        principalTable: "SALES_INVOICE",
                        principalColumns: new[] { "organization_id", "branch_id", "invoice_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SALES_REFUND_SALES_RETURN_organization_id_sales_return_id_b~",
                        columns: x => new { x.organization_id, x.sales_return_id, x.branch_id, x.invoice_id },
                        principalSchema: "sales",
                        principalTable: "SALES_RETURN",
                        principalColumns: new[] { "organization_id", "return_id", "branch_id", "invoice_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SALES_RETURN_LINE",
                schema: "sales",
                columns: table => new
                {
                    return_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    return_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    batch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    destination_location_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity_base = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    refund_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    disposition = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SALES_RETURN_LINE", x => x.return_line_id);
                    table.UniqueConstraint("AK_SALES_RETURN_LINE_organization_id_return_line_id_branch_id_~", x => new { x.organization_id, x.return_line_id, x.branch_id, x.product_id, x.batch_id, x.destination_location_id });
                    table.CheckConstraint("CK_SALES_RETURN_LINE_amounts", "quantity_base > 0 AND refund_amount >= 0");
                    table.CheckConstraint("CK_SALES_RETURN_LINE_disposition", "disposition IN ('RESTOCK', 'QUARANTINE', 'SCRAP')");
                    table.ForeignKey(
                        name: "FK_SALES_RETURN_LINE_INVENTORY_BATCH_organization_id_product_i~",
                        columns: x => new { x.organization_id, x.product_id, x.batch_id },
                        principalSchema: "inventory",
                        principalTable: "INVENTORY_BATCH",
                        principalColumns: new[] { "organization_id", "product_id", "batch_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SALES_RETURN_LINE_INVENTORY_LOCATION_organization_id_branch~",
                        columns: x => new { x.organization_id, x.branch_id, x.destination_location_id },
                        principalSchema: "inventory",
                        principalTable: "INVENTORY_LOCATION",
                        principalColumns: new[] { "organization_id", "branch_id", "location_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SALES_RETURN_LINE_SALES_INVOICE_LINE_organization_id_invoic~",
                        columns: x => new { x.organization_id, x.invoice_id, x.invoice_line_id, x.product_id },
                        principalSchema: "sales",
                        principalTable: "SALES_INVOICE_LINE",
                        principalColumns: new[] { "organization_id", "invoice_id", "invoice_line_id", "product_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SALES_RETURN_LINE_SALES_RETURN_organization_id_return_id_br~",
                        columns: x => new { x.organization_id, x.return_id, x.branch_id, x.invoice_id },
                        principalSchema: "sales",
                        principalTable: "SALES_RETURN",
                        principalColumns: new[] { "organization_id", "return_id", "branch_id", "invoice_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_INVENTORY_TXN_LINE_organization_id_sales_order_line_id_prod~",
                schema: "inventory",
                table: "INVENTORY_TXN_LINE",
                columns: new[] { "organization_id", "sales_order_line_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "IX_INVENTORY_TXN_LINE_organization_id_sales_return_line_id_bra~",
                schema: "inventory",
                table: "INVENTORY_TXN_LINE",
                columns: new[] { "organization_id", "sales_return_line_id", "branch_id", "product_id", "batch_id", "location_id" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_INVENTORY_TXN_LINE_single_source_line",
                schema: "inventory",
                table: "INVENTORY_TXN_LINE",
                sql: "((CASE WHEN sales_order_line_id IS NOT NULL THEN 1 ELSE 0 END) + (CASE WHEN sales_return_line_id IS NOT NULL THEN 1 ELSE 0 END) + (CASE WHEN purchase_order_line_id IS NOT NULL THEN 1 ELSE 0 END) + (CASE WHEN vendor_return_line_id IS NOT NULL THEN 1 ELSE 0 END)) <= 1");

            migrationBuilder.CreateIndex(
                name: "IX_INVENTORY_TXN_org_sales_order_sale_issue",
                schema: "inventory",
                table: "INVENTORY_TXN",
                columns: new[] { "organization_id", "sales_order_id" },
                unique: true,
                filter: "transaction_type = 'SALE_ISSUE' AND sales_order_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_INVENTORY_TXN_org_sales_return_in",
                schema: "inventory",
                table: "INVENTORY_TXN",
                columns: new[] { "organization_id", "sales_return_id" },
                unique: true,
                filter: "transaction_type = 'SALES_RETURN_IN' AND sales_return_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_INVENTORY_TXN_org_sales_return_scrap_out",
                schema: "inventory",
                table: "INVENTORY_TXN",
                columns: new[] { "organization_id", "sales_return_id" },
                unique: true,
                filter: "transaction_type = 'SCRAP_OUT' AND sales_return_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_INVENTORY_TXN_organization_id_branch_id_sales_order_id",
                schema: "inventory",
                table: "INVENTORY_TXN",
                columns: new[] { "organization_id", "branch_id", "sales_order_id" });

            migrationBuilder.CreateIndex(
                name: "IX_INVENTORY_TXN_organization_id_branch_id_sales_return_id",
                schema: "inventory",
                table: "INVENTORY_TXN",
                columns: new[] { "organization_id", "branch_id", "sales_return_id" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_INVENTORY_TXN_source_links",
                schema: "inventory",
                table: "INVENTORY_TXN",
                sql: "(transaction_type = 'SALE_ISSUE' AND sales_order_id IS NOT NULL AND sales_return_id IS NULL AND purchase_order_id IS NULL AND vendor_return_id IS NULL) OR (transaction_type IN ('SALES_RETURN_IN', 'SCRAP_OUT') AND sales_return_id IS NOT NULL AND sales_order_id IS NULL AND purchase_order_id IS NULL AND vendor_return_id IS NULL) OR (transaction_type = 'PURCHASE_RECEIPT' AND purchase_order_id IS NOT NULL AND sales_order_id IS NULL AND sales_return_id IS NULL AND vendor_return_id IS NULL) OR (transaction_type = 'VENDOR_RETURN_OUT' AND vendor_return_id IS NOT NULL AND sales_order_id IS NULL AND sales_return_id IS NULL AND purchase_order_id IS NULL) OR (transaction_type IN ('OPENING_BALANCE', 'ADJUSTMENT_IN', 'ADJUSTMENT_OUT', 'REVERSAL') AND sales_order_id IS NULL AND sales_return_id IS NULL AND purchase_order_id IS NULL AND vendor_return_id IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_BRANCH_ENROLLMENT_runtime_credential_hash",
                schema: "identity",
                table: "BRANCH_ENROLLMENT",
                column: "runtime_credential_hash",
                unique: true,
                filter: "runtime_credential_hash IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SALES_INVOICE_organization_id_branch_id_invoice_no",
                schema: "sales",
                table: "SALES_INVOICE",
                columns: new[] { "organization_id", "branch_id", "invoice_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SALES_INVOICE_organization_id_branch_id_issued_at_invoice_id",
                schema: "sales",
                table: "SALES_INVOICE",
                columns: new[] { "organization_id", "branch_id", "issued_at", "invoice_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_INVOICE_organization_id_branch_id_sales_order_id",
                schema: "sales",
                table: "SALES_INVOICE",
                columns: new[] { "organization_id", "branch_id", "sales_order_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_INVOICE_organization_id_sales_order_id",
                schema: "sales",
                table: "SALES_INVOICE",
                columns: new[] { "organization_id", "sales_order_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SALES_INVOICE_organization_id_updated_at_invoice_id",
                schema: "sales",
                table: "SALES_INVOICE",
                columns: new[] { "organization_id", "updated_at", "invoice_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_INVOICE_LINE_organization_id_product_id_product_uom_id",
                schema: "sales",
                table: "SALES_INVOICE_LINE",
                columns: new[] { "organization_id", "product_id", "product_uom_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_INVOICE_LINE_organization_id_source_order_line_id",
                schema: "sales",
                table: "SALES_INVOICE_LINE",
                columns: new[] { "organization_id", "source_order_line_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SALES_INVOICE_LINE_organization_id_source_order_line_id_pro~",
                schema: "sales",
                table: "SALES_INVOICE_LINE",
                columns: new[] { "organization_id", "source_order_line_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_ORDER_organization_id_branch_id_idempotency_key",
                schema: "sales",
                table: "SALES_ORDER",
                columns: new[] { "organization_id", "branch_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SALES_ORDER_organization_id_branch_id_order_no",
                schema: "sales",
                table: "SALES_ORDER",
                columns: new[] { "organization_id", "branch_id", "order_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SALES_ORDER_organization_id_branch_id_order_status_created_~",
                schema: "sales",
                table: "SALES_ORDER",
                columns: new[] { "organization_id", "branch_id", "order_status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_ORDER_organization_id_created_by_employee_id",
                schema: "sales",
                table: "SALES_ORDER",
                columns: new[] { "organization_id", "created_by_employee_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_ORDER_LINE_organization_id_product_id_product_uom_id",
                schema: "sales",
                table: "SALES_ORDER_LINE",
                columns: new[] { "organization_id", "product_id", "product_uom_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_ORDER_LINE_organization_id_sales_order_id",
                schema: "sales",
                table: "SALES_ORDER_LINE",
                columns: new[] { "organization_id", "sales_order_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_PAYMENT_organization_id_branch_id_idempotency_key",
                schema: "sales",
                table: "SALES_PAYMENT",
                columns: new[] { "organization_id", "branch_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SALES_PAYMENT_organization_id_branch_id_invoice_id",
                schema: "sales",
                table: "SALES_PAYMENT",
                columns: new[] { "organization_id", "branch_id", "invoice_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_PAYMENT_organization_id_invoice_id_paid_at",
                schema: "sales",
                table: "SALES_PAYMENT",
                columns: new[] { "organization_id", "invoice_id", "paid_at" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_PAYMENT_organization_id_received_by_employee_id",
                schema: "sales",
                table: "SALES_PAYMENT",
                columns: new[] { "organization_id", "received_by_employee_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_REFUND_organization_id_branch_id_idempotency_key",
                schema: "sales",
                table: "SALES_REFUND",
                columns: new[] { "organization_id", "branch_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SALES_REFUND_organization_id_branch_id_invoice_id",
                schema: "sales",
                table: "SALES_REFUND",
                columns: new[] { "organization_id", "branch_id", "invoice_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_REFUND_organization_id_processed_by_employee_id",
                schema: "sales",
                table: "SALES_REFUND",
                columns: new[] { "organization_id", "processed_by_employee_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_REFUND_organization_id_sales_return_id",
                schema: "sales",
                table: "SALES_REFUND",
                columns: new[] { "organization_id", "sales_return_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_REFUND_organization_id_sales_return_id_branch_id_invo~",
                schema: "sales",
                table: "SALES_REFUND",
                columns: new[] { "organization_id", "sales_return_id", "branch_id", "invoice_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_RETURN_organization_id_approved_by_employee_id",
                schema: "sales",
                table: "SALES_RETURN",
                columns: new[] { "organization_id", "approved_by_employee_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_RETURN_organization_id_branch_id_idempotency_key",
                schema: "sales",
                table: "SALES_RETURN",
                columns: new[] { "organization_id", "branch_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SALES_RETURN_organization_id_branch_id_invoice_id",
                schema: "sales",
                table: "SALES_RETURN",
                columns: new[] { "organization_id", "branch_id", "invoice_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_RETURN_organization_id_branch_id_received_at_return_id",
                schema: "sales",
                table: "SALES_RETURN",
                columns: new[] { "organization_id", "branch_id", "received_at", "return_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_RETURN_organization_id_branch_id_return_no",
                schema: "sales",
                table: "SALES_RETURN",
                columns: new[] { "organization_id", "branch_id", "return_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SALES_RETURN_organization_id_received_by_employee_id",
                schema: "sales",
                table: "SALES_RETURN",
                columns: new[] { "organization_id", "received_by_employee_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_RETURN_LINE_organization_id_branch_id_destination_loc~",
                schema: "sales",
                table: "SALES_RETURN_LINE",
                columns: new[] { "organization_id", "branch_id", "destination_location_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_RETURN_LINE_organization_id_invoice_id_invoice_line_i~",
                schema: "sales",
                table: "SALES_RETURN_LINE",
                columns: new[] { "organization_id", "invoice_id", "invoice_line_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_RETURN_LINE_organization_id_invoice_line_id_batch_id",
                schema: "sales",
                table: "SALES_RETURN_LINE",
                columns: new[] { "organization_id", "invoice_line_id", "batch_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_RETURN_LINE_organization_id_product_id_batch_id",
                schema: "sales",
                table: "SALES_RETURN_LINE",
                columns: new[] { "organization_id", "product_id", "batch_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SALES_RETURN_LINE_organization_id_return_id_branch_id_invoi~",
                schema: "sales",
                table: "SALES_RETURN_LINE",
                columns: new[] { "organization_id", "return_id", "branch_id", "invoice_id" });

            migrationBuilder.CreateIndex(
                name: "IX_SYNC_INBOX_organization_id_branch_id_branch_sequence",
                schema: "integration",
                table: "SYNC_INBOX",
                columns: new[] { "organization_id", "branch_id", "branch_sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SYNC_OUTBOX_organization_id_branch_id_branch_sequence",
                schema: "integration",
                table: "SYNC_OUTBOX",
                columns: new[] { "organization_id", "branch_id", "branch_sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SYNC_OUTBOX_pending_org_branch_seq",
                schema: "integration",
                table: "SYNC_OUTBOX",
                columns: new[] { "organization_id", "branch_id", "branch_sequence" },
                filter: "synced_at IS NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_INVENTORY_TXN_SALES_ORDER_organization_id_branch_id_sales_o~",
                schema: "inventory",
                table: "INVENTORY_TXN",
                columns: new[] { "organization_id", "branch_id", "sales_order_id" },
                principalSchema: "sales",
                principalTable: "SALES_ORDER",
                principalColumns: new[] { "organization_id", "branch_id", "sales_order_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_INVENTORY_TXN_SALES_RETURN_organization_id_branch_id_sales_~",
                schema: "inventory",
                table: "INVENTORY_TXN",
                columns: new[] { "organization_id", "branch_id", "sales_return_id" },
                principalSchema: "sales",
                principalTable: "SALES_RETURN",
                principalColumns: new[] { "organization_id", "branch_id", "return_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_INVENTORY_TXN_LINE_SALES_ORDER_LINE_organization_id_sales_o~",
                schema: "inventory",
                table: "INVENTORY_TXN_LINE",
                columns: new[] { "organization_id", "sales_order_line_id", "product_id" },
                principalSchema: "sales",
                principalTable: "SALES_ORDER_LINE",
                principalColumns: new[] { "organization_id", "order_line_id", "product_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_INVENTORY_TXN_LINE_SALES_RETURN_LINE_organization_id_sales_~",
                schema: "inventory",
                table: "INVENTORY_TXN_LINE",
                columns: new[] { "organization_id", "sales_return_line_id", "branch_id", "product_id", "batch_id", "location_id" },
                principalSchema: "sales",
                principalTable: "SALES_RETURN_LINE",
                principalColumns: new[] { "organization_id", "return_line_id", "branch_id", "product_id", "batch_id", "destination_location_id" },
                onDelete: ReferentialAction.Restrict);

            // Stage 2 PostgreSQL RLS (11 new tenant-bound tables), sales/sync immutability & deferred
            // source-line ownership triggers, and erp_app least-privilege grants.
            migrationBuilder.Sql(RlsAndAuditProtectionSql.GenerateStage2RlsSql());
            migrationBuilder.Sql(SalesImmutabilityAndSourceConstraintSql.CreateFunctionsAndTriggersSql);
            migrationBuilder.Sql(DatabaseRoleSecuritySql.GenerateAppRoleGrantsSql());
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(SalesImmutabilityAndSourceConstraintSql.DropFunctionsAndTriggersSql);

            migrationBuilder.DropForeignKey(
                name: "FK_INVENTORY_TXN_SALES_ORDER_organization_id_branch_id_sales_o~",
                schema: "inventory",
                table: "INVENTORY_TXN");

            migrationBuilder.DropForeignKey(
                name: "FK_INVENTORY_TXN_SALES_RETURN_organization_id_branch_id_sales_~",
                schema: "inventory",
                table: "INVENTORY_TXN");

            migrationBuilder.DropForeignKey(
                name: "FK_INVENTORY_TXN_LINE_SALES_ORDER_LINE_organization_id_sales_o~",
                schema: "inventory",
                table: "INVENTORY_TXN_LINE");

            migrationBuilder.DropForeignKey(
                name: "FK_INVENTORY_TXN_LINE_SALES_RETURN_LINE_organization_id_sales_~",
                schema: "inventory",
                table: "INVENTORY_TXN_LINE");

            migrationBuilder.DropTable(
                name: "SALES_PAYMENT",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "SALES_REFUND",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "SALES_RETURN_LINE",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "SYNC_BRANCH_CURSOR",
                schema: "integration");

            migrationBuilder.DropTable(
                name: "SYNC_INBOX",
                schema: "integration");

            migrationBuilder.DropTable(
                name: "SYNC_OUTBOX",
                schema: "integration");

            migrationBuilder.DropTable(
                name: "SALES_INVOICE_LINE",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "SALES_RETURN",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "SALES_ORDER_LINE",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "SALES_INVOICE",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "SALES_ORDER",
                schema: "sales");

            migrationBuilder.DropIndex(
                name: "IX_INVENTORY_TXN_LINE_organization_id_sales_order_line_id_prod~",
                schema: "inventory",
                table: "INVENTORY_TXN_LINE");

            migrationBuilder.DropIndex(
                name: "IX_INVENTORY_TXN_LINE_organization_id_sales_return_line_id_bra~",
                schema: "inventory",
                table: "INVENTORY_TXN_LINE");

            migrationBuilder.DropCheckConstraint(
                name: "CK_INVENTORY_TXN_LINE_single_source_line",
                schema: "inventory",
                table: "INVENTORY_TXN_LINE");

            migrationBuilder.DropIndex(
                name: "IX_INVENTORY_TXN_org_sales_order_sale_issue",
                schema: "inventory",
                table: "INVENTORY_TXN");

            migrationBuilder.DropIndex(
                name: "IX_INVENTORY_TXN_org_sales_return_in",
                schema: "inventory",
                table: "INVENTORY_TXN");

            migrationBuilder.DropIndex(
                name: "IX_INVENTORY_TXN_org_sales_return_scrap_out",
                schema: "inventory",
                table: "INVENTORY_TXN");

            migrationBuilder.DropIndex(
                name: "IX_INVENTORY_TXN_organization_id_branch_id_sales_order_id",
                schema: "inventory",
                table: "INVENTORY_TXN");

            migrationBuilder.DropIndex(
                name: "IX_INVENTORY_TXN_organization_id_branch_id_sales_return_id",
                schema: "inventory",
                table: "INVENTORY_TXN");

            migrationBuilder.DropCheckConstraint(
                name: "CK_INVENTORY_TXN_source_links",
                schema: "inventory",
                table: "INVENTORY_TXN");

            migrationBuilder.DropIndex(
                name: "IX_BRANCH_ENROLLMENT_runtime_credential_hash",
                schema: "identity",
                table: "BRANCH_ENROLLMENT");

            migrationBuilder.DropColumn(
                name: "runtime_credential_expires_at",
                schema: "identity",
                table: "BRANCH_ENROLLMENT");

            migrationBuilder.DropColumn(
                name: "runtime_credential_hash",
                schema: "identity",
                table: "BRANCH_ENROLLMENT");
        }
    }
}
