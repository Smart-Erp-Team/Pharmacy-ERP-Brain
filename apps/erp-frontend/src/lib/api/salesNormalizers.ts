/**
 * Pharmacy ERP — Sales Orders, Checkout, Invoices, Returns & Refunds Runtime Normalizers (Stage 2)
 *
 * Validates and normalizes all Stage 2 POS Sales DTOs against
 * `/contracts/schemas/sales.json` and `/contracts/openapi.erp.yaml`:
 *  - SalesOrderLineDto, SalesOrderDto, SalesOrderSummaryDto
 *  - SalesPaymentDto, CompletedSaleLineDto, CompleteSalesOrderResultDto
 *  - SalesInvoiceLineDto, SalesInvoicePaymentSummaryDto, SalesInvoiceRefundSummaryDto,
 *    SalesInvoiceDto, SalesInvoiceSummaryDto
 *  - SalesReturnLineDto, SalesRefundDto, SalesReturnDto, SalesReturnSummaryDto,
 *    SalesReturnLineDetailDto, SalesReturnStockMovementDto, SalesReturnRefundSummaryDto,
 *    SalesReturnDetailDto
 *
 * Architectural invariant:
 *  - Imports primitive guards & shared helpers from `./normalizers` and `./catalogInventoryNormalizers`.
 *  - Enforces native JSON `number` for all quantities, rates, and monetary amounts (rejects string decimals).
 *  - NEVER imports `client.ts` (zero circular imports).
 */

import type {
  NormalizedCompletedSaleLine,
  NormalizedCompleteSalesOrderResult,
  NormalizedEligibleReturnApprover,
  NormalizedSalesInvoice,
  NormalizedSalesInvoiceLine,
  NormalizedSalesInvoicePaymentSummary,
  NormalizedSalesInvoiceRefundSummary,
  NormalizedSalesInvoicesSummary,
  NormalizedSalesInvoiceSummary,
  NormalizedSalesOrder,
  NormalizedSalesOrderLine,
  NormalizedSalesOrderSummary,
  NormalizedSalesPayment,
  NormalizedSalesRefund,
  NormalizedSalesReturn,
  NormalizedSalesReturnDetail,
  NormalizedSalesReturnLine,
  NormalizedSalesReturnLineDetail,
  NormalizedSalesReturnRefund,
  NormalizedSalesReturnRefundSummary,
  NormalizedSalesReturnStockMovement,
  NormalizedSalesReturnSummary,
  OrderChannel,
  PaymentMethod,
  PaymentStatus,
  ReturnDisposition,
  SalesInvoiceStatus,
  SalesOrderStatus,
  SalesPaymentStatus,
  SalesRefundStatus,
  SalesReturnDisposition,
  SalesReturnStatus,
} from '../../types/api';
import {
  isInventoryTransactionStatus,
  isInventoryTransactionType,
} from './catalogInventoryNormalizers';
import {
  ContractValidationError,
  isPlainRecord,
  isUserRole,
  requireArray,
  requireEnum,
  requireInteger,
  requireNullableString,
  requireNumber,
  requireString,
} from './normalizers';

export type {
  NormalizedCompletedSaleLine,
  NormalizedCompleteSalesOrderResult,
  NormalizedEligibleReturnApprover,
  NormalizedSalesInvoice,
  NormalizedSalesInvoiceLine,
  NormalizedSalesInvoicePaymentSummary,
  NormalizedSalesInvoiceRefundSummary,
  NormalizedSalesInvoicesSummary,
  NormalizedSalesInvoiceSummary,
  NormalizedSalesOrder,
  NormalizedSalesOrderLine,
  NormalizedSalesOrderSummary,
  NormalizedSalesPayment,
  NormalizedSalesRefund,
  NormalizedSalesReturn,
  NormalizedSalesReturnDetail,
  NormalizedSalesReturnLine,
  NormalizedSalesReturnLineDetail,
  NormalizedSalesReturnRefund,
  NormalizedSalesReturnRefundSummary,
  NormalizedSalesReturnStockMovement,
  NormalizedSalesReturnSummary,
};

// ---------------------------------------------------------------------------
// Closed Stage 2 Sales vocabularies & type predicates
// ---------------------------------------------------------------------------

export const ORDER_CHANNELS = [
  'POS',
] as const satisfies readonly OrderChannel[];

export const SALES_ORDER_STATUSES = [
  'DRAFT',
  'COMPLETED',
  'CANCELLED',
] as const satisfies readonly SalesOrderStatus[];

export const SALES_INVOICE_STATUSES = [
  'ISSUED',
] as const satisfies readonly SalesInvoiceStatus[];

export const PAYMENT_STATUSES = [
  'PAID',
  'PARTIALLY_REFUNDED',
  'REFUNDED',
] as const satisfies readonly PaymentStatus[];

export const SALES_PAYMENT_STATUSES = PAYMENT_STATUSES;

export const PAYMENT_METHODS = [
  'CASH',
] as const satisfies readonly PaymentMethod[];

export const SALES_RETURN_STATUSES = [
  'DRAFT',
  'POSTED',
  'CANCELLED',
] as const satisfies readonly SalesReturnStatus[];

export const SALES_REFUND_STATUSES = [
  'NOT_REFUNDED',
  'PARTIALLY_REFUNDED',
  'REFUNDED',
] as const satisfies readonly SalesRefundStatus[];

export const SALES_RETURN_DISPOSITIONS = [
  'RESTOCK',
  'QUARANTINE',
  'SCRAP',
] as const satisfies readonly SalesReturnDisposition[];

export const RETURN_DISPOSITIONS = SALES_RETURN_DISPOSITIONS;

export function isOrderChannel(value: unknown): value is OrderChannel {
  return (
    typeof value === 'string' &&
    ORDER_CHANNELS.some((channel) => channel === value)
  );
}

export function isSalesOrderStatus(value: unknown): value is SalesOrderStatus {
  return (
    typeof value === 'string' &&
    SALES_ORDER_STATUSES.some((status) => status === value)
  );
}

export function isSalesInvoiceStatus(
  value: unknown
): value is SalesInvoiceStatus {
  return (
    typeof value === 'string' &&
    SALES_INVOICE_STATUSES.some((status) => status === value)
  );
}

export function isPaymentStatus(value: unknown): value is SalesPaymentStatus {
  return (
    typeof value === 'string' &&
    PAYMENT_STATUSES.some((status) => status === value)
  );
}

export const isSalesPaymentStatus = isPaymentStatus;

export function isPaymentMethod(value: unknown): value is PaymentMethod {
  return (
    typeof value === 'string' &&
    PAYMENT_METHODS.some((method) => method === value)
  );
}

export function isSalesReturnStatus(
  value: unknown
): value is SalesReturnStatus {
  return (
    typeof value === 'string' &&
    SALES_RETURN_STATUSES.some((status) => status === value)
  );
}

export function isSalesRefundStatus(
  value: unknown
): value is SalesRefundStatus {
  return (
    typeof value === 'string' &&
    SALES_REFUND_STATUSES.some((status) => status === value)
  );
}

export function isSalesReturnDisposition(
  value: unknown
): value is ReturnDisposition {
  return (
    typeof value === 'string' &&
    SALES_RETURN_DISPOSITIONS.some((disposition) => disposition === value)
  );
}

export const isReturnDisposition = isSalesReturnDisposition;

// ---------------------------------------------------------------------------
// Internal validation formatting helper
// ---------------------------------------------------------------------------

function formatValidationMessage(
  fieldPath: string,
  reason: string,
  endpoint?: string
): string {
  const prefix = endpoint ? `${endpoint}: ` : '';
  return `${prefix}Expected valid "${fieldPath}" (${reason}).`;
}

// ---------------------------------------------------------------------------
// Sales Order & Atomic Checkout DTO normalizers
// ---------------------------------------------------------------------------

/**
 * Validates and normalizes a `SalesOrderLineDto`
 * (embedded in `SalesOrderDto.lines`).
 */
export function normalizeSalesOrderLine(
  raw: unknown,
  endpoint?: string
): NormalizedSalesOrderLine {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'SalesOrderLineDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    order_line_id: requireString(raw, 'order_line_id', endpoint),
    product_id: requireString(raw, 'product_id', endpoint),
    product_sku: requireNullableString(raw, 'product_sku', endpoint),
    product_name: requireNullableString(raw, 'product_name', endpoint),
    product_uom_id: requireString(raw, 'product_uom_id', endpoint),
    uom_code: requireNullableString(raw, 'uom_code', endpoint),
    entered_qty: requireNumber(raw, 'entered_qty', endpoint),
    conversion_snapshot: requireNumber(raw, 'conversion_snapshot', endpoint),
    quantity_base: requireNumber(raw, 'quantity_base', endpoint),
    unit_price_snapshot: requireNumber(raw, 'unit_price_snapshot', endpoint),
    discount_amount: requireNumber(raw, 'discount_amount', endpoint),
    tax_rate_snapshot: requireNumber(raw, 'tax_rate_snapshot', endpoint),
    tax_amount_snapshot: requireNumber(raw, 'tax_amount_snapshot', endpoint),
    line_total: requireNumber(raw, 'line_total', endpoint),
  };
}

/**
 * Validates and normalizes a `SalesOrderDto`
 * (`POST /sales-orders`, `GET /sales-orders/{id}`, `PUT /sales-orders/{id}/lines`,
 * and `POST /sales-orders/{id}/cancel`).
 */
export function normalizeSalesOrder(
  raw: unknown,
  endpoint?: string
): NormalizedSalesOrder {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'SalesOrderDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    sales_order_id: requireString(raw, 'sales_order_id', endpoint),
    organization_id: requireString(raw, 'organization_id', endpoint),
    branch_id: requireString(raw, 'branch_id', endpoint),
    created_by_employee_id: requireString(
      raw,
      'created_by_employee_id',
      endpoint
    ),
    created_by_employee_name: requireNullableString(
      raw,
      'created_by_employee_name',
      endpoint
    ),
    order_no: requireString(raw, 'order_no', endpoint),
    channel: requireEnum(raw, 'channel', isOrderChannel, endpoint),
    order_status: requireEnum(
      raw,
      'order_status',
      isSalesOrderStatus,
      endpoint
    ),
    currency_code: requireString(raw, 'currency_code', endpoint),
    estimated_subtotal: requireNumber(raw, 'estimated_subtotal', endpoint),
    estimated_discount_total: requireNumber(
      raw,
      'estimated_discount_total',
      endpoint
    ),
    estimated_tax_total: requireNumber(raw, 'estimated_tax_total', endpoint),
    estimated_grand_total: requireNumber(
      raw,
      'estimated_grand_total',
      endpoint
    ),
    idempotency_key: requireString(raw, 'idempotency_key', endpoint, {
      allowEmpty: true,
    }),
    created_at: requireString(raw, 'created_at', endpoint),
    completed_at: requireNullableString(raw, 'completed_at', endpoint),
    lines: requireArray(
      raw,
      'lines',
      (item) => normalizeSalesOrderLine(item, endpoint),
      endpoint
    ),
  };
}

/**
 * Validates and normalizes a `SalesOrderSummaryDto`
 * (`GET /sales-orders` paginated items).
 */
export function normalizeSalesOrderSummary(
  raw: unknown,
  endpoint?: string
): NormalizedSalesOrderSummary {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'SalesOrderSummaryDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    sales_order_id: requireString(raw, 'sales_order_id', endpoint),
    branch_id: requireString(raw, 'branch_id', endpoint),
    order_no: requireString(raw, 'order_no', endpoint),
    channel: requireEnum(raw, 'channel', isOrderChannel, endpoint),
    order_status: requireEnum(
      raw,
      'order_status',
      isSalesOrderStatus,
      endpoint
    ),
    currency_code: requireString(raw, 'currency_code', endpoint),
    estimated_grand_total: requireNumber(
      raw,
      'estimated_grand_total',
      endpoint
    ),
    line_count: requireInteger(raw, 'line_count', endpoint),
    created_by_employee_id: requireString(
      raw,
      'created_by_employee_id',
      endpoint
    ),
    created_at: requireString(raw, 'created_at', endpoint),
    completed_at: requireNullableString(raw, 'completed_at', endpoint),
  };
}

/**
 * Validates and normalizes a `SalesPaymentDto`
 * (embedded in `CompleteSalesOrderResultDto.payment`).
 */
export function normalizeSalesPayment(
  raw: unknown,
  endpoint?: string
): NormalizedSalesPayment {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'SalesPaymentDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    payment_id: requireString(raw, 'payment_id', endpoint),
    organization_id: requireString(raw, 'organization_id', endpoint),
    branch_id: requireString(raw, 'branch_id', endpoint),
    invoice_id: requireString(raw, 'invoice_id', endpoint),
    received_by_employee_id: requireString(
      raw,
      'received_by_employee_id',
      endpoint
    ),
    amount_due: requireNumber(raw, 'amount_due', endpoint),
    cash_tendered_amount: requireNumber(raw, 'cash_tendered_amount', endpoint),
    change_amount: requireNumber(raw, 'change_amount', endpoint),
    method: requireEnum(raw, 'method', isPaymentMethod, endpoint),
    idempotency_key: requireString(raw, 'idempotency_key', endpoint, {
      allowEmpty: true,
    }),
    paid_at: requireString(raw, 'paid_at', endpoint),
    note: requireNullableString(raw, 'note', endpoint),
  };
}

/**
 * Validates and normalizes a `CompletedSaleLineDto`
 * (embedded in `CompleteSalesOrderResultDto.lines`).
 */
export function normalizeCompletedSaleLine(
  raw: unknown,
  endpoint?: string
): NormalizedCompletedSaleLine {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'CompletedSaleLineDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    invoice_line_id: requireString(raw, 'invoice_line_id', endpoint),
    source_order_line_id: requireString(raw, 'source_order_line_id', endpoint),
    product_id: requireString(raw, 'product_id', endpoint),
    product_uom_id: requireString(raw, 'product_uom_id', endpoint),
    entered_qty: requireNumber(raw, 'entered_qty', endpoint),
    conversion_snapshot: requireNumber(raw, 'conversion_snapshot', endpoint),
    quantity_base: requireNumber(raw, 'quantity_base', endpoint),
    unit_price_snapshot: requireNumber(raw, 'unit_price_snapshot', endpoint),
    discount_amount: requireNumber(raw, 'discount_amount', endpoint),
    tax_rate_snapshot: requireNumber(raw, 'tax_rate_snapshot', endpoint),
    tax_amount: requireNumber(raw, 'tax_amount', endpoint),
    net_amount: requireNumber(raw, 'net_amount', endpoint),
    line_total: requireNumber(raw, 'line_total', endpoint),
    unit_cost_snapshot: requireNumber(raw, 'unit_cost_snapshot', endpoint),
  };
}

/**
 * Validates and normalizes a `CompleteSalesOrderResultDto`
 * (`POST /sales-orders/{id}/complete`).
 */
export function normalizeCompleteSalesOrderResult(
  raw: unknown,
  endpoint?: string
): NormalizedCompleteSalesOrderResult {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'CompleteSalesOrderResultDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    sales_order_id: requireString(raw, 'sales_order_id', endpoint),
    order_no: requireString(raw, 'order_no', endpoint),
    order_status: requireEnum(
      raw,
      'order_status',
      isSalesOrderStatus,
      endpoint
    ),
    completed_at: requireString(raw, 'completed_at', endpoint),
    invoice_id: requireString(raw, 'invoice_id', endpoint),
    invoice_no: requireString(raw, 'invoice_no', endpoint),
    invoice_status: requireEnum(
      raw,
      'invoice_status',
      isSalesInvoiceStatus,
      endpoint
    ),
    payment_status: requireEnum(
      raw,
      'payment_status',
      isPaymentStatus,
      endpoint
    ),
    currency_code: requireString(raw, 'currency_code', endpoint),
    subtotal: requireNumber(raw, 'subtotal', endpoint),
    discount_total: requireNumber(raw, 'discount_total', endpoint),
    tax_total: requireNumber(raw, 'tax_total', endpoint),
    grand_total: requireNumber(raw, 'grand_total', endpoint),
    paid_amount: requireNumber(raw, 'paid_amount', endpoint),
    refunded_amount: requireNumber(raw, 'refunded_amount', endpoint),
    issued_at: requireString(raw, 'issued_at', endpoint),
    payment: normalizeSalesPayment(raw.payment, endpoint),
    inventory_txn_id: requireString(raw, 'inventory_txn_id', endpoint),
    inventory_txn_no: requireString(raw, 'inventory_txn_no', endpoint),
    lines: requireArray(
      raw,
      'lines',
      (item) => normalizeCompletedSaleLine(item, endpoint),
      endpoint
    ),
  };
}

// ---------------------------------------------------------------------------
// Sales Invoice DTO normalizers
// ---------------------------------------------------------------------------

/**
 * Validates and normalizes a `SalesInvoiceLineDto`
 * (embedded in `SalesInvoiceDto.lines`).
 */
export function normalizeSalesInvoiceLine(
  raw: unknown,
  endpoint?: string
): NormalizedSalesInvoiceLine {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'SalesInvoiceLineDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    invoice_line_id: requireString(raw, 'invoice_line_id', endpoint),
    source_order_line_id: requireString(raw, 'source_order_line_id', endpoint),
    product_id: requireString(raw, 'product_id', endpoint),
    product_sku: requireNullableString(raw, 'product_sku', endpoint),
    product_name: requireNullableString(raw, 'product_name', endpoint),
    product_uom_id: requireString(raw, 'product_uom_id', endpoint),
    uom_code: requireNullableString(raw, 'uom_code', endpoint),
    entered_qty: requireNumber(raw, 'entered_qty', endpoint),
    conversion_snapshot: requireNumber(raw, 'conversion_snapshot', endpoint),
    quantity_base: requireNumber(raw, 'quantity_base', endpoint),
    unit_price_snapshot: requireNumber(raw, 'unit_price_snapshot', endpoint),
    discount_amount: requireNumber(raw, 'discount_amount', endpoint),
    tax_rate_snapshot: requireNumber(raw, 'tax_rate_snapshot', endpoint),
    tax_amount: requireNumber(raw, 'tax_amount', endpoint),
    net_amount: requireNumber(raw, 'net_amount', endpoint),
    line_total: requireNumber(raw, 'line_total', endpoint),
    unit_cost_snapshot: requireNumber(raw, 'unit_cost_snapshot', endpoint),
  };
}

/**
 * Validates and normalizes a `SalesInvoicePaymentSummaryDto`
 * (embedded in `SalesInvoiceDto.payments`).
 */
export function normalizeSalesInvoicePaymentSummary(
  raw: unknown,
  endpoint?: string
): NormalizedSalesInvoicePaymentSummary {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'SalesInvoicePaymentSummaryDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    payment_id: requireString(raw, 'payment_id', endpoint),
    received_by_employee_id: requireString(
      raw,
      'received_by_employee_id',
      endpoint
    ),
    received_by_employee_name: requireNullableString(
      raw,
      'received_by_employee_name',
      endpoint
    ),
    amount_due: requireNumber(raw, 'amount_due', endpoint),
    cash_tendered_amount: requireNumber(raw, 'cash_tendered_amount', endpoint),
    change_amount: requireNumber(raw, 'change_amount', endpoint),
    method: requireEnum(raw, 'method', isPaymentMethod, endpoint),
    paid_at: requireString(raw, 'paid_at', endpoint),
    note: requireNullableString(raw, 'note', endpoint),
  };
}

/**
 * Validates and normalizes a `SalesInvoiceRefundSummaryDto`
 * (embedded in `SalesInvoiceDto.refunds`).
 */
export function normalizeSalesInvoiceRefundSummary(
  raw: unknown,
  endpoint?: string
): NormalizedSalesInvoiceRefundSummary {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'SalesInvoiceRefundSummaryDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    refund_id: requireString(raw, 'refund_id', endpoint),
    sales_return_id: requireString(raw, 'sales_return_id', endpoint),
    processed_by_employee_id: requireString(
      raw,
      'processed_by_employee_id',
      endpoint
    ),
    processed_by_employee_name: requireNullableString(
      raw,
      'processed_by_employee_name',
      endpoint
    ),
    amount: requireNumber(raw, 'amount', endpoint),
    method: requireEnum(raw, 'method', isPaymentMethod, endpoint),
    refunded_at: requireString(raw, 'refunded_at', endpoint),
  };
}

/**
 * Validates and normalizes a `SalesInvoiceDto`
 * (`GET /sales-invoices/{id}`).
 */
export function normalizeSalesInvoice(
  raw: unknown,
  endpoint?: string
): NormalizedSalesInvoice {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'SalesInvoiceDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    invoice_id: requireString(raw, 'invoice_id', endpoint),
    organization_id: requireString(raw, 'organization_id', endpoint),
    branch_id: requireString(raw, 'branch_id', endpoint),
    sales_order_id: requireString(raw, 'sales_order_id', endpoint),
    invoice_no: requireString(raw, 'invoice_no', endpoint),
    status: requireEnum(raw, 'status', isSalesInvoiceStatus, endpoint),
    currency_code: requireString(raw, 'currency_code', endpoint),
    subtotal: requireNumber(raw, 'subtotal', endpoint),
    discount_total: requireNumber(raw, 'discount_total', endpoint),
    tax_total: requireNumber(raw, 'tax_total', endpoint),
    grand_total: requireNumber(raw, 'grand_total', endpoint),
    paid_amount: requireNumber(raw, 'paid_amount', endpoint),
    refunded_amount: requireNumber(raw, 'refunded_amount', endpoint),
    payment_status: requireEnum(
      raw,
      'payment_status',
      isPaymentStatus,
      endpoint
    ),
    issued_at: requireString(raw, 'issued_at', endpoint),
    lines: requireArray(
      raw,
      'lines',
      (item) => normalizeSalesInvoiceLine(item, endpoint),
      endpoint
    ),
    payments: requireArray(
      raw,
      'payments',
      (item) => normalizeSalesInvoicePaymentSummary(item, endpoint),
      endpoint
    ),
    refunds: requireArray(
      raw,
      'refunds',
      (item) => normalizeSalesInvoiceRefundSummary(item, endpoint),
      endpoint
    ),
  };
}

/**
 * Validates and normalizes a `SalesInvoiceSummaryDto`
 * (`GET /sales-invoices` paginated items).
 */
export function normalizeSalesInvoiceSummary(
  raw: unknown,
  endpoint?: string
): NormalizedSalesInvoiceSummary {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'SalesInvoiceSummaryDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    invoice_id: requireString(raw, 'invoice_id', endpoint),
    branch_id: requireString(raw, 'branch_id', endpoint),
    sales_order_id: requireString(raw, 'sales_order_id', endpoint),
    invoice_no: requireString(raw, 'invoice_no', endpoint),
    status: requireEnum(raw, 'status', isSalesInvoiceStatus, endpoint),
    currency_code: requireString(raw, 'currency_code', endpoint),
    subtotal: requireNumber(raw, 'subtotal', endpoint),
    discount_total: requireNumber(raw, 'discount_total', endpoint),
    tax_total: requireNumber(raw, 'tax_total', endpoint),
    grand_total: requireNumber(raw, 'grand_total', endpoint),
    paid_amount: requireNumber(raw, 'paid_amount', endpoint),
    refunded_amount: requireNumber(raw, 'refunded_amount', endpoint),
    payment_status: requireEnum(
      raw,
      'payment_status',
      isPaymentStatus,
      endpoint
    ),
    issued_at: requireString(raw, 'issued_at', endpoint),
  };
}

/**
 * Validates and normalizes a `SalesInvoicesSummaryDto`
 * (`GET /sales-invoices/summary`).
 */
export function normalizeSalesInvoicesSummary(
  raw: unknown,
  endpoint?: string
): NormalizedSalesInvoicesSummary {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'SalesInvoicesSummaryDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    currency_code: requireString(raw, 'currency_code', endpoint),
    invoice_count: requireInteger(raw, 'invoice_count', endpoint),
    gross_sales: requireNumber(raw, 'gross_sales', endpoint),
    total_subtotal: requireNumber(raw, 'total_subtotal', endpoint),
    total_discount: requireNumber(raw, 'total_discount', endpoint),
    total_tax: requireNumber(raw, 'total_tax', endpoint),
    total_paid: requireNumber(raw, 'total_paid', endpoint),
    total_refunded: requireNumber(raw, 'total_refunded', endpoint),
    net_sales: requireNumber(raw, 'net_sales', endpoint),
    returns_count: requireInteger(raw, 'returns_count', endpoint),
    pending_refund_returns_count: requireInteger(
      raw,
      'pending_refund_returns_count',
      endpoint
    ),
    pending_refund_amount: requireNumber(
      raw,
      'pending_refund_amount',
      endpoint
    ),
  };
}

// ---------------------------------------------------------------------------
// Sales Return & Refund DTO normalizers
// ---------------------------------------------------------------------------

/**
 * Validates and normalizes an `EligibleReturnApproverDto`
 * (`GET /sales-returns/eligible-approvers` array items).
 */
export function normalizeEligibleReturnApprover(
  raw: unknown,
  endpoint?: string
): NormalizedEligibleReturnApprover {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'EligibleReturnApproverDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    employee_id: requireString(raw, 'employee_id', endpoint),
    full_name: requireString(raw, 'full_name', endpoint),
    role: requireEnum(raw, 'role', isUserRole, endpoint),
    job_title: requireString(raw, 'job_title', endpoint),
  };
}

/**
 * Validates and normalizes a `SalesReturnLineDto`
 * (embedded in `SalesReturnDto.lines`).
 */
export function normalizeSalesReturnLine(
  raw: unknown,
  endpoint?: string
): NormalizedSalesReturnLine {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'SalesReturnLineDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    return_line_id: requireString(raw, 'return_line_id', endpoint),
    invoice_line_id: requireString(raw, 'invoice_line_id', endpoint),
    product_id: requireString(raw, 'product_id', endpoint),
    batch_id: requireString(raw, 'batch_id', endpoint),
    destination_location_id: requireString(
      raw,
      'destination_location_id',
      endpoint
    ),
    quantity_base: requireNumber(raw, 'quantity_base', endpoint),
    refund_amount: requireNumber(raw, 'refund_amount', endpoint),
    disposition: requireEnum(
      raw,
      'disposition',
      isSalesReturnDisposition,
      endpoint
    ),
  };
}

/**
 * Validates and normalizes a `SalesRefundDto`
 * (embedded as nullable `SalesReturnDto.refund`).
 */
export function normalizeSalesRefund(
  raw: unknown,
  endpoint?: string
): NormalizedSalesRefund {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'SalesRefundDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    refund_id: requireString(raw, 'refund_id', endpoint),
    sales_return_id: requireString(raw, 'sales_return_id', endpoint),
    invoice_id: requireString(raw, 'invoice_id', endpoint),
    branch_id: requireString(raw, 'branch_id', endpoint),
    processed_by_employee_id: requireString(
      raw,
      'processed_by_employee_id',
      endpoint
    ),
    amount: requireNumber(raw, 'amount', endpoint),
    method: requireEnum(raw, 'method', isPaymentMethod, endpoint),
    idempotency_key: requireString(raw, 'idempotency_key', endpoint, {
      allowEmpty: true,
    }),
    refunded_at: requireString(raw, 'refunded_at', endpoint),
  };
}

export const normalizeSalesReturnRefund = normalizeSalesRefund;

/**
 * Validates and normalizes a `SalesReturnDto`
 * (`POST /sales-returns`).
 */
export function normalizeSalesReturn(
  raw: unknown,
  endpoint?: string
): NormalizedSalesReturn {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'SalesReturnDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  if (!('refund' in raw) || raw.refund === undefined) {
    throw new ContractValidationError(
      formatValidationMessage(
        'refund',
        'must be a SalesRefundDto object or null',
        endpoint
      ),
      endpoint
    );
  }

  const refund =
    raw.refund === null ? null : normalizeSalesRefund(raw.refund, endpoint);

  return {
    return_id: requireString(raw, 'return_id', endpoint),
    organization_id: requireString(raw, 'organization_id', endpoint),
    branch_id: requireString(raw, 'branch_id', endpoint),
    invoice_id: requireString(raw, 'invoice_id', endpoint),
    return_no: requireString(raw, 'return_no', endpoint),
    status: requireEnum(raw, 'status', isSalesReturnStatus, endpoint),
    reason_code: requireString(raw, 'reason_code', endpoint),
    received_by_employee_id: requireString(
      raw,
      'received_by_employee_id',
      endpoint
    ),
    approved_by_employee_id: requireNullableString(
      raw,
      'approved_by_employee_id',
      endpoint
    ),
    refund_amount: requireNumber(raw, 'refund_amount', endpoint),
    refund_status: requireEnum(
      raw,
      'refund_status',
      isSalesRefundStatus,
      endpoint
    ),
    idempotency_key: requireString(raw, 'idempotency_key', endpoint, {
      allowEmpty: true,
    }),
    received_at: requireString(raw, 'received_at', endpoint),
    return_stock_txn_id: requireNullableString(
      raw,
      'return_stock_txn_id',
      endpoint
    ),
    scrap_out_txn_id: requireNullableString(raw, 'scrap_out_txn_id', endpoint),
    refund,
    lines: requireArray(
      raw,
      'lines',
      (item) => normalizeSalesReturnLine(item, endpoint),
      endpoint
    ),
  };
}

/**
 * Validates and normalizes a `SalesReturnSummaryDto`
 * (`GET /sales-returns` paginated items).
 */
export function normalizeSalesReturnSummary(
  raw: unknown,
  endpoint?: string
): NormalizedSalesReturnSummary {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'SalesReturnSummaryDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    return_id: requireString(raw, 'return_id', endpoint),
    branch_id: requireString(raw, 'branch_id', endpoint),
    invoice_id: requireString(raw, 'invoice_id', endpoint),
    invoice_no: requireNullableString(raw, 'invoice_no', endpoint),
    return_no: requireString(raw, 'return_no', endpoint),
    status: requireEnum(raw, 'status', isSalesReturnStatus, endpoint),
    reason_code: requireString(raw, 'reason_code', endpoint),
    refund_amount: requireNumber(raw, 'refund_amount', endpoint),
    refund_status: requireEnum(
      raw,
      'refund_status',
      isSalesRefundStatus,
      endpoint
    ),
    received_by_employee_id: requireString(
      raw,
      'received_by_employee_id',
      endpoint
    ),
    approved_by_employee_id: requireNullableString(
      raw,
      'approved_by_employee_id',
      endpoint
    ),
    received_at: requireString(raw, 'received_at', endpoint),
  };
}

/**
 * Validates and normalizes a `SalesReturnLineDetailDto`
 * (embedded in `SalesReturnDetailDto.lines`).
 */
export function normalizeSalesReturnLineDetail(
  raw: unknown,
  endpoint?: string
): NormalizedSalesReturnLineDetail {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'SalesReturnLineDetailDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    return_line_id: requireString(raw, 'return_line_id', endpoint),
    invoice_line_id: requireString(raw, 'invoice_line_id', endpoint),
    product_id: requireString(raw, 'product_id', endpoint),
    product_sku: requireNullableString(raw, 'product_sku', endpoint),
    product_name: requireNullableString(raw, 'product_name', endpoint),
    batch_id: requireString(raw, 'batch_id', endpoint),
    batch_number: requireNullableString(raw, 'batch_number', endpoint),
    destination_location_id: requireString(
      raw,
      'destination_location_id',
      endpoint
    ),
    destination_location_code: requireNullableString(
      raw,
      'destination_location_code',
      endpoint
    ),
    quantity_base: requireNumber(raw, 'quantity_base', endpoint),
    refund_amount: requireNumber(raw, 'refund_amount', endpoint),
    disposition: requireEnum(
      raw,
      'disposition',
      isSalesReturnDisposition,
      endpoint
    ),
  };
}

/**
 * Validates and normalizes a `SalesReturnStockMovementDto`
 * (embedded in `SalesReturnDetailDto.stock_movements`).
 */
export function normalizeSalesReturnStockMovement(
  raw: unknown,
  endpoint?: string
): NormalizedSalesReturnStockMovement {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'SalesReturnStockMovementDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    inventory_txn_id: requireString(raw, 'inventory_txn_id', endpoint),
    transaction_no: requireString(raw, 'transaction_no', endpoint),
    transaction_type: requireEnum(
      raw,
      'transaction_type',
      isInventoryTransactionType,
      endpoint
    ),
    status: requireEnum(raw, 'status', isInventoryTransactionStatus, endpoint),
    posted_at: requireNullableString(raw, 'posted_at', endpoint),
  };
}

/**
 * Validates and normalizes a `SalesReturnRefundSummaryDto`
 * (embedded in `SalesReturnDetailDto.refunds`).
 */
export function normalizeSalesReturnRefundSummary(
  raw: unknown,
  endpoint?: string
): NormalizedSalesReturnRefundSummary {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'SalesReturnRefundSummaryDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    refund_id: requireString(raw, 'refund_id', endpoint),
    processed_by_employee_id: requireString(
      raw,
      'processed_by_employee_id',
      endpoint
    ),
    processed_by_employee_name: requireNullableString(
      raw,
      'processed_by_employee_name',
      endpoint
    ),
    amount: requireNumber(raw, 'amount', endpoint),
    method: requireEnum(raw, 'method', isPaymentMethod, endpoint),
    refunded_at: requireString(raw, 'refunded_at', endpoint),
  };
}

/**
 * Validates and normalizes a `SalesReturnDetailDto`
 * (`GET /sales-returns/{id}`).
 */
export function normalizeSalesReturnDetail(
  raw: unknown,
  endpoint?: string
): NormalizedSalesReturnDetail {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'SalesReturnDetailDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    return_id: requireString(raw, 'return_id', endpoint),
    organization_id: requireString(raw, 'organization_id', endpoint),
    branch_id: requireString(raw, 'branch_id', endpoint),
    invoice_id: requireString(raw, 'invoice_id', endpoint),
    invoice_no: requireNullableString(raw, 'invoice_no', endpoint),
    return_no: requireString(raw, 'return_no', endpoint),
    status: requireEnum(raw, 'status', isSalesReturnStatus, endpoint),
    reason_code: requireString(raw, 'reason_code', endpoint),
    received_by_employee_id: requireString(
      raw,
      'received_by_employee_id',
      endpoint
    ),
    received_by_employee_name: requireNullableString(
      raw,
      'received_by_employee_name',
      endpoint
    ),
    approved_by_employee_id: requireNullableString(
      raw,
      'approved_by_employee_id',
      endpoint
    ),
    approved_by_employee_name: requireNullableString(
      raw,
      'approved_by_employee_name',
      endpoint
    ),
    refund_amount: requireNumber(raw, 'refund_amount', endpoint),
    refund_status: requireEnum(
      raw,
      'refund_status',
      isSalesRefundStatus,
      endpoint
    ),
    idempotency_key: requireString(raw, 'idempotency_key', endpoint, {
      allowEmpty: true,
    }),
    received_at: requireString(raw, 'received_at', endpoint),
    lines: requireArray(
      raw,
      'lines',
      (item) => normalizeSalesReturnLineDetail(item, endpoint),
      endpoint
    ),
    stock_movements: requireArray(
      raw,
      'stock_movements',
      (item) => normalizeSalesReturnStockMovement(item, endpoint),
      endpoint
    ),
    refunds: requireArray(
      raw,
      'refunds',
      (item) => normalizeSalesReturnRefundSummary(item, endpoint),
      endpoint
    ),
  };
}
