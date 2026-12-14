import { RETURN_WINDOW_DAYS } from '../lib/api/salesDateRange';
/**
 * Pharmacy ERP — Stage 2 POS Sales Orders, Invoices & Returns MSW Handlers
 *
 * Stateful in-memory handlers covering all 14 Stage 2 POS endpoints:
 *  - POST   /api/v1/sales-orders
 *  - GET    /api/v1/sales-orders
 *  - GET    /api/v1/sales-orders/:id
 *  - PUT    /api/v1/sales-orders/:id/lines
 *  - POST   /api/v1/sales-orders/:id/complete
 *  - POST   /api/v1/sales-orders/:id/cancel
 *  - GET    /api/v1/sales-invoices
 *  - GET    /api/v1/sales-invoices/summary
 *  - GET    /api/v1/sales-invoices/:id
 *  - POST   /api/v1/sales-returns
 *  - GET    /api/v1/sales-returns
 *  - GET    /api/v1/sales-returns/eligible-approvers
 *  - GET    /api/v1/sales-returns/:id
 *  - POST   /api/v1/sales-returns/:id/refund
 */

import { http, HttpResponse } from 'msw';
import { isSalesTimestamp } from '../lib/api/salesDateRange';
import { IDEMPOTENCY_KEY_MAX_LENGTH } from '../lib/api/idempotency';
import { isPlainRecord } from '../lib/api/normalizers';
import {
  DEFAULT_PAGE,
  DEFAULT_PAGE_SIZE,
  MAX_PAGE_SIZE,
} from '../lib/api/pagination';
import {
  isPaymentMethod,
  isPaymentStatus,
  isSalesOrderStatus,
  isSalesReturnDisposition,
} from '../lib/api/salesNormalizers';
import type {
  CompletedSaleLine,
  CompleteSalesOrderResult,
  EligibleReturnApprover,
  ErrorCode,
  InventoryLocation,
  InventoryTxn,
  InventoryTxnLine,
  NormalizedApiErrorDetail,
  NormalizedApiErrorEnvelope,
  NormalizedCurrentUser,
  PagedResult,
  Product,
  ProductUom,
  ReturnDisposition,
  SalesInvoice,
  SalesInvoiceLine,
  SalesInvoicePaymentSummary,
  SalesInvoiceRefundSummary,
  SalesInvoicesSummary,
  SalesInvoiceSummary,
  SalesOrder,
  SalesOrderLine,
  SalesOrderStatus,
  SalesOrderSummary,
  SalesPayment,
  SalesPaymentStatus,
  SalesRefund,
  SalesReturn,
  SalesReturnDetail,
  SalesReturnLine,
  SalesReturnLineDetail,
  SalesReturnRefundSummary,
  SalesReturnStockMovement,
  SalesReturnSummary,
  StockBalance,
} from '../types/api';
import { MOCK_BRANCH_IDS } from './branchHandlers';
import { INITIAL_EMPLOYEES } from './employeeHandlers';
import {
  commitMockStock,
  findMockInventoryBatch,
  getMockInventoryLocations,
  nextTransactionNo,
  resetMockInventory,
  snapshotMockBalances,
} from './inventoryHandlers';
import { mockPayloadSignature } from './mockWrites';
import {
  cloneSalesInvoice,
  cloneSalesOrder,
  cloneSalesReturn,
  cloneSalesReturnDetail,
  createInitialSalesDataset,
  daysBetweenBusinessDates,
  findSalesEmployee,
  getMockCapabilities,
  MOCK_CURRENCY_CODE,
  MOCK_SALES_EMPLOYEE_IDS,
  MOCK_SALES_EMPLOYEES,
  ORGANIZATION_ID,
  readMockAuthSession,
  resolveMockUserForCapabilities,
  roundAwayFromZero,
  toOrgBusinessDate,
  type MockSalesDataset,
  type MockSalesEmployeeProfile,
  type SaleIssueBatchSplit,
  type StoredSalesReturnRecord,
} from './salesSeed';

const MAX_ORDER_LINES = 200;
const MAX_RETURN_LINES = 200;

const ZERO_UUID = '00000000-0000-0000-0000-000000000000';
const UUID_REGEX =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const ACTIVE_BRANCH_CODES: Readonly<Record<string, string>> = {
  [MOCK_BRANCH_IDS.DOWNTOWN]: 'MED-DT',
  [MOCK_BRANCH_IDS.ALEXANDRIA]: 'MED-ALX',
};

type SalesIdempotentBody = SalesOrder | CompleteSalesOrderResult | SalesReturn;

interface IdempotencyCachedResponse {
  payloadSignature: string;
  status: number;
  body: SalesIdempotentBody;
  locationHeader?: string;
}

let dataset: MockSalesDataset = createInitialSalesDataset();
let idempotencyStore = new Map<string, IdempotencyCachedResponse>();
let idCounter = 100;
let orderSeqCounter = 10;
let invoiceSeqCounter = 10;
let returnSeqCounter = 10;

export function countMockDraftOrders(branchIds: readonly string[] | null) {
  return dataset.orders.filter(
    (order) =>
      order.order_status === 'DRAFT' &&
      (!branchIds || branchIds.includes(order.branch_id))
  ).length;
}

export function resetMockSales(): void {
  dataset = createInitialSalesDataset();
  idempotencyStore = new Map<string, IdempotencyCachedResponse>();
  idCounter = 100;
  orderSeqCounter = 10;
  invoiceSeqCounter = 10;
  returnSeqCounter = 10;
  resetMockInventory();
}

export function appendMockSalesData(extra: {
  products?: readonly Product[];
  invoices?: readonly SalesInvoice[];
}): void {
  if (extra.products) {
    const existingProductIds = new Set(
      dataset.catalog.map((item) => item.product_id)
    );
    for (const product of extra.products) {
      if (!existingProductIds.has(product.product_id)) {
        dataset.catalog.push({
          ...product,
          uoms: product.uoms.map((uom) => ({ ...uom })),
        });
        existingProductIds.add(product.product_id);
      }
    }
  }

  if (extra.invoices) {
    const existingInvoiceIds = new Set(
      dataset.invoices.map((item) => item.invoice_id)
    );
    for (const invoice of extra.invoices) {
      if (!existingInvoiceIds.has(invoice.invoice_id)) {
        dataset.invoices.push(invoice);
        existingInvoiceIds.add(invoice.invoice_id);
      }
    }
  }
}

/**
 * Updates a product UOM price (and optional tax rate) in the active mock sales
 * catalog so tests can verify server-authoritative repricing on draft updates.
 */
export function setMockSalesProductPrice(
  productId: string,
  productUomId: string,
  saleUnitPrice: number,
  taxRate?: number
): void {
  dataset.catalog = dataset.catalog.map((product) => {
    if (product.product_id !== productId) {
      return product;
    }
    return {
      ...product,
      tax_rate: taxRate ?? product.tax_rate,
      uoms: product.uoms.map((uom) =>
        uom.product_uom_id === productUomId
          ? { ...uom, sale_unit_price: saleUnitPrice }
          : uom
      ),
    };
  });
}

/**
 * Overrides on-hand/available base quantity for a branch/product/batch row in the
 * mock sales stock pool so tests can deterministically exercise FEFO & 409 OUT_OF_STOCK.
 */
export function setMockSalesStock(
  branchId: string,
  productId: string,
  batchId: string,
  onHandQtyBase: number
): void {
  const businessDate = toOrgBusinessDate(new Date());
  const updated = snapshotMockBalances().map((balance) => {
    if (
      balance.branch_id !== branchId ||
      balance.product_id !== productId ||
      balance.batch_id !== batchId
    ) {
      return balance;
    }
    const location = getMockInventoryLocations().find(
      (loc) => loc.location_id === balance.location_id
    );
    const sellable = isBalanceSellable(balance, location, businessDate);
    const clamped = roundAwayFromZero(Math.max(0, onHandQtyBase), 4);
    return {
      ...balance,
      on_hand_qty_base: clamped,
      available_qty_base: sellable ? clamped : 0,
      row_version: balance.row_version + 1,
    };
  });
  commitMockStock(updated);
}

/**
 * Returns cloned mock sales stock balances (optionally filtered by branch)
 * so tests can assert RESTOCK / QUARANTINE / SCRAP / SALE_ISSUE stock effects.
 */
export function getMockSalesStockBalances(branchId?: string): StockBalance[] {
  return snapshotMockBalances().filter(
    (balance) => !branchId || balance.branch_id === branchId
  );
}

// ---------------------------------------------------------------------------
// Utility & Error Envelope Builders
// ---------------------------------------------------------------------------

function nextUuid(segment: string): string {
  idCounter += 1;
  return `22222222-${segment}-4111-8111-${String(idCounter).padStart(12, '0')}`;
}

function nextOrderNo(branchId: string): string {
  orderSeqCounter += 1;
  const branchCode = ACTIVE_BRANCH_CODES[branchId] ?? 'MED-DT';
  return `POS-${branchCode}-${String(orderSeqCounter).padStart(4, '0')}`;
}

function nextInvoiceNo(branchId: string): string {
  invoiceSeqCounter += 1;
  const branchCode = ACTIVE_BRANCH_CODES[branchId] ?? 'MED-DT';
  return `INV-${branchCode}-${String(invoiceSeqCounter).padStart(4, '0')}`;
}

function nextReturnNo(branchId: string): string {
  returnSeqCounter += 1;
  const branchCode = ACTIVE_BRANCH_CODES[branchId] ?? 'MED-DT';
  return `RET-${branchCode}-${String(returnSeqCounter).padStart(4, '0')}`;
}

function stockMovementLine(
  line: Pick<
    SalesOrderLine,
    'product_id' | 'product_uom_id' | 'conversion_snapshot'
  >,
  split: SaleIssueBatchSplit,
  quantityDelta: number,
  locationId = split.location_id
): InventoryTxnLine {
  return {
    inventory_txn_line_id: nextUuid('acdc'),
    product_id: line.product_id,
    product_uom_id: line.product_uom_id,
    location_id: locationId,
    batch_id: split.batch_id,
    batch_number: split.batch_number,
    entered_qty: Math.abs(quantityDelta) / line.conversion_snapshot,
    conversion_snapshot: line.conversion_snapshot,
    quantity_delta_base: quantityDelta,
    unit_cost_base: split.unit_cost_base,
  };
}

function createErrorResponse(
  status: number,
  code: ErrorCode,
  message: string,
  traceId: string,
  details: NormalizedApiErrorDetail[] = []
): Response {
  const envelope: NormalizedApiErrorEnvelope = {
    error: {
      code,
      message,
      details,
      trace_id: traceId,
    },
  };
  return HttpResponse.json(envelope, { status });
}

function isFiniteNumber(value: unknown): value is number {
  return typeof value === 'number' && Number.isFinite(value);
}

function readTrimmedString(value: unknown): string {
  return typeof value === 'string' ? value.trim() : '';
}

function hasAtMostTwoDecimals(value: number): boolean {
  return Math.abs(value * 100 - Math.round(value * 100)) < 1e-9;
}

function parseTimestampBoundary(raw: string): number | null {
  return isSalesTimestamp(raw) ? Date.parse(raw) : null;
}

function parseIntegerParam(raw: string | null, fallback: number) {
  if (raw === null) {
    return { valid: true as const, value: fallback };
  }
  const trimmed = raw.trim();
  if (trimmed.length === 0) {
    return { valid: false as const, value: fallback };
  }
  const parsed = Number(trimmed);
  if (!Number.isInteger(parsed)) {
    return { valid: false as const, value: fallback };
  }
  return { valid: true as const, value: parsed };
}

function validatePagination(
  url: URL,
  details: NormalizedApiErrorDetail[]
): { page: number; pageSize: number } {
  const pageResult = parseIntegerParam(
    url.searchParams.get('page'),
    DEFAULT_PAGE
  );
  const pageSizeResult = parseIntegerParam(
    url.searchParams.get('page_size'),
    DEFAULT_PAGE_SIZE
  );

  if (!pageResult.valid || pageResult.value < 1) {
    details.push({
      field: 'page',
      issue: 'Page must be an integer greater than or equal to 1.',
    });
  }
  if (
    !pageSizeResult.valid ||
    pageSizeResult.value < 1 ||
    pageSizeResult.value > MAX_PAGE_SIZE
  ) {
    details.push({
      field: 'page_size',
      issue: `Page size must be an integer between 1 and ${MAX_PAGE_SIZE}.`,
    });
  }

  return {
    page: pageResult.value,
    pageSize: pageSizeResult.value,
  };
}

function buildPagedResult<TItem>(
  filtered: readonly TItem[],
  page: number,
  pageSize: number
): PagedResult<TItem> {
  const totalCount = filtered.length;
  const start = (page - 1) * pageSize;
  const items = filtered.slice(start, start + pageSize);
  const nextCursor = page * pageSize < totalCount ? String(page + 1) : null;

  return {
    items,
    page,
    page_size: pageSize,
    total_count: totalCount,
    next_cursor: nextCursor,
  };
}

// ---------------------------------------------------------------------------
// Runtime, Auth, Scope, Branch & Idempotency Guards
// ---------------------------------------------------------------------------

function checkBranchLocalWriteRuntime(): Response | null {
  const caps = getMockCapabilities();
  if (caps.runtime_mode === 'Cloud') {
    return createErrorResponse(
      404,
      'NOT_FOUND',
      'POS write endpoints are only available in BranchLocal runtime mode.',
      'mock-trace-sales-runtime-blocked'
    );
  }
  return null;
}

type ActorResolution =
  | { ok: true; actor: NormalizedCurrentUser }
  | { ok: false; response: Response };

function resolveRequestActor(request: Request): ActorResolution {
  const session = readMockAuthSession();
  if (
    !session ||
    request.headers.get('Authorization') !== 'Bearer ' + session.access_token
  ) {
    return {
      ok: false,
      response: createErrorResponse(
        401,
        'UNAUTHORIZED',
        'A valid sales session is required.',
        'mock-trace-sales-unauthorized'
      ),
    };
  }
  return { ok: true, actor: resolveMockUserForCapabilities(session.baseUser) };
}

function isActorAuthorizedForBranch(
  actor: NormalizedCurrentUser,
  branchId: string
): boolean {
  if (actor.branch_scope === 'ALL') {
    return true;
  }
  return actor.branch_ids.includes(branchId);
}

function requireSalesReadAccess(request: Request): ActorResolution {
  const resolved = resolveRequestActor(request);
  if (!resolved.ok) {
    return resolved;
  }
  const { actor } = resolved;
  const hasAllowedRole =
    actor.role === 'Admin' ||
    actor.role === 'Pharmacist' ||
    actor.role === 'Cashier';
  if (!hasAllowedRole || !actor.scopes.includes('sales:read')) {
    return {
      ok: false,
      response: createErrorResponse(
        403,
        'FORBIDDEN',
        'SalesReadAccess (sales:read) is required for this endpoint.',
        'mock-trace-sales-read-forbidden'
      ),
    };
  }
  return resolved;
}

function requirePosOrderWriteAccess(request: Request): ActorResolution {
  const resolved = resolveRequestActor(request);
  if (!resolved.ok) {
    return resolved;
  }
  const { actor } = resolved;
  const hasAllowedRole =
    actor.role === 'Admin' ||
    actor.role === 'Pharmacist' ||
    actor.role === 'Cashier';
  if (!hasAllowedRole || !actor.scopes.includes('sales:write')) {
    return {
      ok: false,
      response: createErrorResponse(
        403,
        'FORBIDDEN',
        'PosCashierOrAdmin (Admin, Pharmacist, or Cashier with sales:write) is required.',
        'mock-trace-sales-order-write-forbidden'
      ),
    };
  }
  return resolved;
}

function requireSalesReturnWriteAccess(request: Request): ActorResolution {
  const resolved = resolveRequestActor(request);
  if (!resolved.ok) {
    return resolved;
  }
  const { actor } = resolved;
  const hasAllowedRole =
    actor.role === 'Admin' ||
    actor.role === 'Pharmacist' ||
    actor.role === 'Cashier';
  if (!hasAllowedRole || !actor.scopes.includes('return:write')) {
    return {
      ok: false,
      response: createErrorResponse(
        403,
        'FORBIDDEN',
        'SalesReturnWriteAccess (return:write) is required to post a sales return.',
        'mock-trace-sales-return-write-forbidden'
      ),
    };
  }
  return resolved;
}

function forbiddenBranchResponse(branchId: string): Response {
  return createErrorResponse(
    403,
    'FORBIDDEN_BRANCH',
    `You are not authorized to access branch "${branchId}".`,
    'mock-trace-sales-forbidden-branch'
  );
}

interface ParsedIdempotency {
  effectiveKey: string;
  compositeKey: string;
  payloadSignature: string;
}

function parseIdempotencyKey(
  request: Request,
  body: Record<string, unknown>
): { ok: true; value: ParsedIdempotency } | { ok: false; response: Response } {
  const headerKey = request.headers.get('Idempotency-Key')?.trim() ?? '';
  const bodyKey =
    typeof body.idempotency_key === 'string' ? body.idempotency_key.trim() : '';
  const effectiveKey = headerKey || bodyKey;

  if (!effectiveKey) {
    return {
      ok: false,
      response: createErrorResponse(
        400,
        'MALFORMED_REQUEST',
        'The idempotency key is required.',
        'mock-trace-sales-idempotency-missing',
        [
          {
            field: 'Idempotency-Key',
            issue: 'The idempotency key is required.',
          },
        ]
      ),
    };
  }

  if (effectiveKey.length > IDEMPOTENCY_KEY_MAX_LENGTH) {
    return {
      ok: false,
      response: createErrorResponse(
        422,
        'VALIDATION_ERROR',
        'Invalid idempotency key.',
        'mock-trace-sales-idempotency-length',
        [
          {
            field: 'idempotency_key',
            issue: `Idempotency key must be at most ${IDEMPOTENCY_KEY_MAX_LENGTH} characters.`,
          },
        ]
      ),
    };
  }

  const pathname = new URL(request.url).pathname;
  const compositeKey = JSON.stringify([
    request.method.toUpperCase(),
    pathname,
    effectiveKey,
  ]);
  const payloadSignature = mockPayloadSignature(body);

  return {
    ok: true,
    value: {
      effectiveKey,
      compositeKey,
      payloadSignature,
    },
  };
}

function checkIdempotencyReplay(parsed: ParsedIdempotency): Response | null {
  const existing = idempotencyStore.get(parsed.compositeKey);
  if (!existing) {
    return null;
  }
  if (existing.payloadSignature !== parsed.payloadSignature) {
    return createErrorResponse(
      409,
      'IDEMPOTENCY_MISMATCH',
      'Idempotency-Key was already used with a different request payload.',
      'mock-trace-sales-idempotency-mismatch'
    );
  }
  const cloned = structuredClone(existing.body);
  const headers = existing.locationHeader
    ? { Location: existing.locationHeader }
    : undefined;
  return HttpResponse.json(cloned, {
    status: existing.status,
    headers,
  });
}

function storeIdempotencyResponse(
  parsed: ParsedIdempotency,
  status: number,
  body: SalesIdempotentBody,
  locationHeader?: string
): void {
  idempotencyStore.set(parsed.compositeKey, {
    payloadSignature: parsed.payloadSignature,
    status,
    body: structuredClone(body),
    locationHeader,
  });
}

// ---------------------------------------------------------------------------
// Server-Authoritative Pricing & FEFO Stock Helpers
// ---------------------------------------------------------------------------

function resolveCatalogProductAndUom(
  productId: string,
  productUomId: string
): { product?: Product; uom?: ProductUom } {
  const product = dataset.catalog.find((item) => item.product_id === productId);
  if (!product) {
    return {};
  }
  const uom = product.uoms.find(
    (candidate) => candidate.product_uom_id === productUomId
  );
  return { product, uom };
}

function priceOrderLines(
  rawLines: unknown,
  details: NormalizedApiErrorDetail[]
): SalesOrderLine[] {
  if (!Array.isArray(rawLines)) {
    details.push({
      field: 'lines',
      issue: 'Lines must be an array with 1 to 200 items.',
    });
    return [];
  }
  if (rawLines.length < 1 || rawLines.length > MAX_ORDER_LINES) {
    details.push({
      field: 'lines',
      issue: `Order must contain between 1 and ${MAX_ORDER_LINES} lines.`,
    });
    return [];
  }

  const pricedLines: SalesOrderLine[] = [];

  for (let i = 0; i < rawLines.length; i += 1) {
    const rawLine = rawLines[i];
    const prefix = `lines[${i}]`;
    if (!isPlainRecord(rawLine)) {
      details.push({
        field: prefix,
        issue: 'Order line must be a JSON object.',
      });
      continue;
    }

    const productId = readTrimmedString(rawLine.product_id);
    const productUomId = readTrimmedString(rawLine.product_uom_id);
    const enteredQty = rawLine.entered_qty;

    let lineValid = true;
    if (!productId) {
      details.push({
        field: `${prefix}.product_id`,
        issue: 'Product ID is required.',
      });
      lineValid = false;
    }
    if (!productUomId) {
      details.push({
        field: `${prefix}.product_uom_id`,
        issue: 'Product UOM ID is required.',
      });
      lineValid = false;
    }
    if (!isFiniteNumber(enteredQty) || enteredQty <= 0) {
      details.push({
        field: `${prefix}.entered_qty`,
        issue: 'Entered quantity must be a finite number greater than 0.',
      });
      lineValid = false;
    }

    if (!lineValid || !isFiniteNumber(enteredQty)) {
      continue;
    }

    const { product, uom } = resolveCatalogProductAndUom(
      productId,
      productUomId
    );
    if (!product || !product.is_active) {
      details.push({
        field: `${prefix}.product_id`,
        issue: 'Product was not found or is inactive.',
      });
      continue;
    }
    if (
      !uom ||
      !uom.is_active ||
      !uom.is_sellable ||
      uom.sale_unit_price === null
    ) {
      details.push({
        field: `${prefix}.product_uom_id`,
        issue: 'Product UOM must be active, sellable, and have a sale price.',
      });
      continue;
    }

    const conversionSnapshot = uom.conversion_to_base;
    const quantityBase = roundAwayFromZero(enteredQty * conversionSnapshot, 4);
    const unitPriceSnapshot = uom.sale_unit_price;
    const discountAmount = 0;
    const netAmount = roundAwayFromZero(
      enteredQty * unitPriceSnapshot - discountAmount,
      2
    );
    const taxRateSnapshot = product.tax_rate;
    const taxAmountSnapshot = roundAwayFromZero(netAmount * taxRateSnapshot, 2);
    const lineTotal = roundAwayFromZero(netAmount + taxAmountSnapshot, 2);

    pricedLines.push({
      order_line_id: nextUuid('9999'),
      product_id: product.product_id,
      product_sku: product.sku,
      product_name: product.name,
      product_uom_id: uom.product_uom_id,
      uom_code: uom.uom_code,
      entered_qty: enteredQty,
      conversion_snapshot: conversionSnapshot,
      quantity_base: quantityBase,
      unit_price_snapshot: unitPriceSnapshot,
      discount_amount: discountAmount,
      tax_rate_snapshot: taxRateSnapshot,
      tax_amount_snapshot: taxAmountSnapshot,
      line_total: lineTotal,
    });
  }

  return pricedLines;
}

function computeOrderTotals(lines: readonly SalesOrderLine[]) {
  let subtotal = 0;
  let discountTotal = 0;
  let taxTotal = 0;
  let grandTotal = 0;

  for (const line of lines) {
    const net = roundAwayFromZero(
      line.entered_qty * line.unit_price_snapshot - line.discount_amount,
      2
    );
    subtotal = roundAwayFromZero(subtotal + net, 2);
    discountTotal = roundAwayFromZero(discountTotal + line.discount_amount, 2);
    taxTotal = roundAwayFromZero(taxTotal + line.tax_amount_snapshot, 2);
    grandTotal = roundAwayFromZero(grandTotal + line.line_total, 2);
  }

  return {
    estimated_subtotal: subtotal,
    estimated_discount_total: discountTotal,
    estimated_tax_total: taxTotal,
    estimated_grand_total: grandTotal,
  };
}

function isBalanceSellable(
  balance: StockBalance,
  location: InventoryLocation | undefined,
  businessDate: string
): boolean {
  if (
    !location ||
    location.location_type !== 'SELLABLE' ||
    !location.is_sellable ||
    !location.is_active
  ) {
    return false;
  }
  if (balance.quality_status !== 'AVAILABLE') {
    return false;
  }
  if (balance.expires_on !== null && balance.expires_on <= businessDate) {
    return false;
  }
  return true;
}

function compareFefoLots(left: StockBalance, right: StockBalance): number {
  if (left.expires_on !== right.expires_on) {
    if (left.expires_on === null) {
      return 1;
    }
    if (right.expires_on === null) {
      return -1;
    }
    return left.expires_on.localeCompare(right.expires_on);
  }
  if (left.batch_id !== right.batch_id) {
    return left.batch_id.localeCompare(right.batch_id);
  }
  return left.location_id.localeCompare(right.location_id);
}

function findBranchDestinationLocation(
  branchId: string,
  disposition: ReturnDisposition,
  originalLocationId: string
): InventoryLocation | undefined {
  if (disposition === 'RESTOCK') {
    const original = getMockInventoryLocations().find(
      (loc) =>
        loc.location_id === originalLocationId &&
        loc.branch_id === branchId &&
        loc.location_type === 'SELLABLE' &&
        loc.is_sellable &&
        loc.is_active
    );
    if (original) {
      return original;
    }
    return getMockInventoryLocations().find(
      (loc) =>
        loc.branch_id === branchId &&
        loc.location_type === 'SELLABLE' &&
        loc.is_sellable &&
        loc.is_active
    );
  }
  if (disposition === 'QUARANTINE') {
    return getMockInventoryLocations().find(
      (loc) =>
        loc.branch_id === branchId &&
        loc.location_type === 'QUARANTINE' &&
        loc.is_active
    );
  }
  return getMockInventoryLocations().find(
    (loc) =>
      loc.branch_id === branchId &&
      loc.location_type === 'SCRAP' &&
      loc.is_active
  );
}

function applyReturnStockDelta(
  stockBalances: StockBalance[],
  params: {
    branchId: string;
    product: Product | undefined;
    fallbackSku: string;
    fallbackName: string;
    location: InventoryLocation;
    batchId: string;
    batchNumber: string;
    qtyDeltaBase: number;
    unitCostBase: number;
    now: string;
    businessDate: string;
  }
): void {
  const existingIndex = stockBalances.findIndex(
    (bal) =>
      bal.branch_id === params.branchId &&
      bal.location_id === params.location.location_id &&
      bal.batch_id === params.batchId
  );

  if (existingIndex >= 0) {
    const current = stockBalances[existingIndex];
    if (!current) {
      return;
    }
    const nextOnHand = roundAwayFromZero(
      Math.max(0, current.on_hand_qty_base + params.qtyDeltaBase),
      4
    );
    const sellable = isBalanceSellable(
      current,
      params.location,
      params.businessDate
    );
    let nextCost = current.average_unit_cost;
    if (params.qtyDeltaBase > 0 && nextOnHand > 0) {
      nextCost = roundAwayFromZero(
        (current.on_hand_qty_base * current.average_unit_cost +
          params.qtyDeltaBase * params.unitCostBase) /
          nextOnHand,
        4
      );
    }
    stockBalances[existingIndex] = {
      ...current,
      on_hand_qty_base: nextOnHand,
      available_qty_base: sellable ? nextOnHand : 0,
      average_unit_cost: nextCost,
      updated_at: params.now,
      row_version: current.row_version + 1,
    };
    return;
  }

  const initialOnHand = roundAwayFromZero(Math.max(0, params.qtyDeltaBase), 4);
  const batch = findMockInventoryBatch(params.batchId);
  const newBalance: StockBalance = {
    organization_id: ORGANIZATION_ID,
    branch_id: params.branchId,
    product_id: params.product?.product_id ?? '',
    product_sku: params.product?.sku ?? params.fallbackSku,
    product_name: params.product?.name ?? params.fallbackName,
    base_uom_code: params.product?.base_uom_code ?? 'UNIT',
    location_id: params.location.location_id,
    location_code: params.location.location_code,
    location_type: params.location.location_type,
    is_location_sellable: params.location.is_sellable,
    batch_id: params.batchId,
    batch_number: params.batchNumber,
    manufactured_on: batch?.manufactured_on ?? null,
    expires_on: batch?.expires_on ?? null,
    quality_status: batch?.quality_status ?? 'AVAILABLE',
    on_hand_qty_base: initialOnHand,
    available_qty_base: 0,
    average_unit_cost: params.unitCostBase,
    updated_at: params.now,
    row_version: 1,
  };
  if (isBalanceSellable(newBalance, params.location, params.businessDate)) {
    newBalance.available_qty_base = initialOnHand;
  }
  stockBalances.push(newBalance);
}

// ---------------------------------------------------------------------------
// DTO Summary Projectors
// ---------------------------------------------------------------------------

function toSalesOrderSummary(order: SalesOrder): SalesOrderSummary {
  return {
    sales_order_id: order.sales_order_id,
    branch_id: order.branch_id,
    order_no: order.order_no,
    channel: order.channel,
    order_status: order.order_status,
    currency_code: order.currency_code,
    estimated_grand_total: order.estimated_grand_total,
    line_count: order.lines.length,
    created_by_employee_id: order.created_by_employee_id,
    created_at: order.created_at,
    completed_at: order.completed_at,
  };
}

function toSalesInvoiceSummary(invoice: SalesInvoice): SalesInvoiceSummary {
  return {
    invoice_id: invoice.invoice_id,
    branch_id: invoice.branch_id,
    sales_order_id: invoice.sales_order_id,
    invoice_no: invoice.invoice_no,
    status: invoice.status,
    currency_code: invoice.currency_code,
    subtotal: invoice.subtotal,
    discount_total: invoice.discount_total,
    tax_total: invoice.tax_total,
    grand_total: invoice.grand_total,
    paid_amount: invoice.paid_amount,
    refunded_amount: invoice.refunded_amount,
    payment_status: invoice.payment_status,
    issued_at: invoice.issued_at,
  };
}

function toSalesReturnSummary(detail: SalesReturnDetail): SalesReturnSummary {
  return {
    return_id: detail.return_id,
    branch_id: detail.branch_id,
    invoice_id: detail.invoice_id,
    invoice_no: detail.invoice_no,
    return_no: detail.return_no,
    status: detail.status,
    reason_code: detail.reason_code,
    refund_amount: detail.refund_amount,
    refund_status: detail.refund_status,
    received_by_employee_id: detail.received_by_employee_id,
    approved_by_employee_id: detail.approved_by_employee_id,
    received_at: detail.received_at,
  };
}

function isValidUuid(value: string): boolean {
  return UUID_REGEX.test(value) && value !== ZERO_UUID;
}

function resolveEmployeeDisplayName(employeeId: string): string | null {
  return findSalesEmployee(employeeId)?.full_name ?? null;
}

function resolveEmployeeJobTitle(employee: MockSalesEmployeeProfile): string {
  const fromDirectory = INITIAL_EMPLOYEES.find(
    (item) => item.employee_id === employee.employee_id
  )?.job_title;
  if (fromDirectory && fromDirectory.trim().length > 0) {
    return fromDirectory;
  }
  if (employee.employee_id === MOCK_SALES_EMPLOYEE_IDS.PHARM_SARAH) {
    return 'Clinical Pharmacist';
  }
  if (employee.employee_id === MOCK_SALES_EMPLOYEE_IDS.PHARM_ALX_NADIA) {
    return 'Branch Pharmacist';
  }
  if (employee.role === 'Admin') {
    return 'Pharmacy Director';
  }
  if (employee.role === 'Pharmacist') {
    return 'Dispensing Pharmacist';
  }
  return 'POS Cashier';
}

function computeAuthoritativeDeferredRefundAmount(
  record: StoredSalesReturnRecord,
  invoice: SalesInvoice
): number {
  const explicitLineSum = roundAwayFromZero(
    record.createDto.lines.reduce((sum, line) => sum + line.refund_amount, 0),
    2
  );
  if (explicitLineSum > 0) {
    return explicitLineSum;
  }

  const invoiceLinesById = new Map<string, SalesInvoiceLine>(
    invoice.lines.map((line) => [line.invoice_line_id, line])
  );

  // Track totals across all POSTED returns on the invoice for GA-001 & cent-residual parity.
  const totalReturnedByLine = new Map<string, number>();
  const priorRefundedByLine = new Map<string, number>();
  const nonRefundedQtyByLine = new Map<string, number>();

  for (const existing of dataset.returns) {
    if (
      existing.createDto.invoice_id !== invoice.invoice_id ||
      existing.createDto.status !== 'POSTED'
    ) {
      continue;
    }
    const isUnrefunded = existing.createDto.refund_status === 'NOT_REFUNDED';
    for (const retLine of existing.createDto.lines) {
      totalReturnedByLine.set(
        retLine.invoice_line_id,
        roundAwayFromZero(
          (totalReturnedByLine.get(retLine.invoice_line_id) ?? 0) +
            retLine.quantity_base,
          4
        )
      );
      priorRefundedByLine.set(
        retLine.invoice_line_id,
        roundAwayFromZero(
          (priorRefundedByLine.get(retLine.invoice_line_id) ?? 0) +
            retLine.refund_amount,
          2
        )
      );
      if (isUnrefunded) {
        nonRefundedQtyByLine.set(
          retLine.invoice_line_id,
          roundAwayFromZero(
            (nonRefundedQtyByLine.get(retLine.invoice_line_id) ?? 0) +
              retLine.quantity_base,
            4
          )
        );
      }
    }
  }

  const qtyByInvoiceLine = new Map<string, number>();
  for (const retLine of record.createDto.lines) {
    qtyByInvoiceLine.set(
      retLine.invoice_line_id,
      roundAwayFromZero(
        (qtyByInvoiceLine.get(retLine.invoice_line_id) ?? 0) +
          retLine.quantity_base,
        4
      )
    );
  }

  let totalRefund = 0;
  for (const [invoiceLineId, returnQtyForLine] of qtyByInvoiceLine.entries()) {
    const invoiceLine = invoiceLinesById.get(invoiceLineId);
    if (!invoiceLine || invoiceLine.quantity_base <= 0) {
      continue;
    }

    const totalReturnedQty =
      totalReturnedByLine.get(invoiceLineId) ?? returnQtyForLine;
    const priorRefunded = priorRefundedByLine.get(invoiceLineId) ?? 0;
    const allNonRefundedQty =
      nonRefundedQtyByLine.get(invoiceLineId) ?? returnQtyForLine;
    const otherUnrefundedQty = roundAwayFromZero(
      Math.max(0, allNonRefundedQty - returnQtyForLine),
      4
    );

    const refundableLineCap =
      otherUnrefundedQty <= 1e-9
        ? invoiceLine.line_total
        : roundAwayFromZero(
            invoiceLine.line_total *
              ((invoiceLine.quantity_base - otherUnrefundedQty) /
                invoiceLine.quantity_base),
            2
          );
    const maxLineRefundRemaining = roundAwayFromZero(
      Math.max(0, refundableLineCap - priorRefunded),
      2
    );

    const rawLineRefund =
      Math.abs(totalReturnedQty - invoiceLine.quantity_base) <= 1e-6 &&
      otherUnrefundedQty <= 1e-9
        ? maxLineRefundRemaining
        : roundAwayFromZero(
            (invoiceLine.line_total * returnQtyForLine) /
              invoiceLine.quantity_base,
            2
          );

    const clamped = Math.min(
      Math.max(0, rawLineRefund),
      maxLineRefundRemaining
    );
    totalRefund = roundAwayFromZero(totalRefund + clamped, 2);
  }

  return totalRefund;
}

// ---------------------------------------------------------------------------
// MSW Handlers (11 Stage 2 POS Endpoints)
// ---------------------------------------------------------------------------

export const salesHandlers = [
  // =========================================================================
  // 1. POST /api/v1/sales-orders (BranchLocal only, PosCashierOrAdmin)
  // =========================================================================
  http.post('*/api/v1/sales-orders', async ({ request }) => {
    const runtimeError = checkBranchLocalWriteRuntime();
    if (runtimeError) {
      return runtimeError;
    }

    const auth = requirePosOrderWriteAccess(request);
    if (!auth.ok) {
      return auth.response;
    }

    const body: unknown = await request.json().catch(() => null);
    if (!isPlainRecord(body)) {
      return createErrorResponse(
        400,
        'MALFORMED_REQUEST',
        'Sales order request body must be a valid JSON object.',
        'mock-trace-sales-order-malformed'
      );
    }

    const idempotency = parseIdempotencyKey(request, body);
    if (!idempotency.ok) {
      return idempotency.response;
    }

    const branchId = readTrimmedString(body.branch_id);
    if (branchId && !isActorAuthorizedForBranch(auth.actor, branchId)) {
      return forbiddenBranchResponse(branchId);
    }

    const replay = checkIdempotencyReplay(idempotency.value);
    if (replay) {
      return replay;
    }

    const details: NormalizedApiErrorDetail[] = [];
    if (!branchId) {
      details.push({ field: 'branch_id', issue: 'Branch ID is required.' });
    } else if (!ACTIVE_BRANCH_CODES[branchId]) {
      details.push({
        field: 'branch_id',
        issue: 'Branch was not found or is inactive.',
      });
    }

    const lines = priceOrderLines(body.lines, details);
    if (details.length > 0) {
      return createErrorResponse(
        422,
        'VALIDATION_ERROR',
        'Sales order validation failed.',
        'mock-trace-sales-order-validation',
        details
      );
    }

    const totals = computeOrderTotals(lines);
    const now = new Date().toISOString();
    const orderId = nextUuid('9999');

    const created: SalesOrder = {
      sales_order_id: orderId,
      organization_id: ORGANIZATION_ID,
      branch_id: branchId,
      created_by_employee_id: auth.actor.employee_id,
      created_by_employee_name: resolveEmployeeDisplayName(
        auth.actor.employee_id
      ),
      order_no: nextOrderNo(branchId),
      channel: 'POS',
      order_status: 'DRAFT',
      currency_code: MOCK_CURRENCY_CODE,
      ...totals,
      idempotency_key: idempotency.value.effectiveKey,
      created_at: now,
      completed_at: null,
      lines,
    };

    dataset.orders = [created, ...dataset.orders];
    const locationHeader = `/api/v1/sales-orders/${created.sales_order_id}`;
    storeIdempotencyResponse(idempotency.value, 201, created, locationHeader);

    return HttpResponse.json(cloneSalesOrder(created), {
      status: 201,
      headers: { Location: locationHeader },
    });
  }),

  // =========================================================================
  // 2. GET /api/v1/sales-orders (Both runtimes, SalesReadAccess)
  // =========================================================================
  http.get('*/api/v1/sales-orders', ({ request }) => {
    const auth = requireSalesReadAccess(request);
    if (!auth.ok) {
      return auth.response;
    }

    const url = new URL(request.url);
    const details: NormalizedApiErrorDetail[] = [];

    const branchId = url.searchParams.get('branch_id')?.trim() ?? '';
    const rawStatus = url.searchParams.get('status')?.trim() ?? '';
    const rawFromDate = url.searchParams.get('from_date')?.trim() ?? '';
    const rawToDate = url.searchParams.get('to_date')?.trim() ?? '';

    let statusFilter: SalesOrderStatus | null = null;
    if (rawStatus) {
      if (isSalesOrderStatus(rawStatus)) {
        statusFilter = rawStatus;
      } else {
        details.push({
          field: 'status',
          issue: 'Status must be DRAFT, COMPLETED, or CANCELLED.',
        });
      }
    }

    let fromMs: number | null = null;
    if (rawFromDate) {
      fromMs = parseTimestampBoundary(rawFromDate);
      if (fromMs === null) {
        details.push({
          field: 'from_date',
          issue: 'from_date must be a valid date-time with a time zone.',
        });
      }
    }

    let toMs: number | null = null;
    if (rawToDate) {
      toMs = parseTimestampBoundary(rawToDate);
      if (toMs === null) {
        details.push({
          field: 'to_date',
          issue: 'to_date must be a valid date-time with a time zone.',
        });
      }
    }

    const { page, pageSize } = validatePagination(url, details);

    if (details.length > 0) {
      return createErrorResponse(
        422,
        'VALIDATION_ERROR',
        'Invalid sales order list query parameters.',
        'mock-trace-sales-orders-list-validation',
        details
      );
    }

    if (branchId && !isActorAuthorizedForBranch(auth.actor, branchId)) {
      return forbiddenBranchResponse(branchId);
    }

    const filtered = dataset.orders
      .filter((order) => {
        if (!isActorAuthorizedForBranch(auth.actor, order.branch_id)) {
          return false;
        }
        if (branchId && order.branch_id !== branchId) {
          return false;
        }
        if (statusFilter !== null && order.order_status !== statusFilter) {
          return false;
        }
        const createdMs = Date.parse(order.created_at);
        if (fromMs !== null && createdMs < fromMs) {
          return false;
        }
        if (toMs !== null && createdMs > toMs) {
          return false;
        }
        return true;
      })
      .sort((a, b) => Date.parse(b.created_at) - Date.parse(a.created_at))
      .map(toSalesOrderSummary);

    return HttpResponse.json(buildPagedResult(filtered, page, pageSize), {
      status: 200,
    });
  }),

  // =========================================================================
  // 3. GET /api/v1/sales-orders/:id (Both runtimes, SalesReadAccess)
  // =========================================================================
  http.get('*/api/v1/sales-orders/:id', ({ params, request }) => {
    const auth = requireSalesReadAccess(request);
    if (!auth.ok) {
      return auth.response;
    }

    const id = typeof params.id === 'string' ? params.id : '';
    const order = dataset.orders.find((item) => item.sales_order_id === id);
    if (!order) {
      return createErrorResponse(
        404,
        'NOT_FOUND',
        'Sales order was not found.',
        'mock-trace-sales-order-not-found'
      );
    }

    if (!isActorAuthorizedForBranch(auth.actor, order.branch_id)) {
      return forbiddenBranchResponse(order.branch_id);
    }

    return HttpResponse.json(cloneSalesOrder(order), { status: 200 });
  }),

  // =========================================================================
  // 4. PUT /api/v1/sales-orders/:id/lines (BranchLocal only, PosCashierOrAdmin)
  // =========================================================================
  http.put('*/api/v1/sales-orders/:id/lines', async ({ params, request }) => {
    const runtimeError = checkBranchLocalWriteRuntime();
    if (runtimeError) {
      return runtimeError;
    }

    const auth = requirePosOrderWriteAccess(request);
    if (!auth.ok) {
      return auth.response;
    }

    const body: unknown = await request.json().catch(() => null);
    if (!isPlainRecord(body)) {
      return createErrorResponse(
        400,
        'MALFORMED_REQUEST',
        'Replace lines request body must be a valid JSON object.',
        'mock-trace-sales-order-lines-malformed'
      );
    }

    const idempotency = parseIdempotencyKey(request, body);
    if (!idempotency.ok) {
      return idempotency.response;
    }

    const id = typeof params.id === 'string' ? params.id : '';
    const orderIndex = dataset.orders.findIndex(
      (item) => item.sales_order_id === id
    );
    const current = orderIndex >= 0 ? dataset.orders[orderIndex] : undefined;
    if (!current) {
      return createErrorResponse(
        404,
        'NOT_FOUND',
        'Sales order was not found.',
        'mock-trace-sales-order-not-found'
      );
    }

    if (!isActorAuthorizedForBranch(auth.actor, current.branch_id)) {
      return forbiddenBranchResponse(current.branch_id);
    }

    const replay = checkIdempotencyReplay(idempotency.value);
    if (replay) {
      return replay;
    }

    if (current.order_status !== 'DRAFT') {
      return createErrorResponse(
        409,
        'INVALID_STATE_TRANSITION',
        `Cannot replace lines on a ${current.order_status} sales order.`,
        'mock-trace-sales-order-invalid-state'
      );
    }

    const details: NormalizedApiErrorDetail[] = [];
    const lines = priceOrderLines(body.lines, details);
    if (details.length > 0) {
      return createErrorResponse(
        422,
        'VALIDATION_ERROR',
        'Replace order lines validation failed.',
        'mock-trace-sales-order-lines-validation',
        details
      );
    }

    const totals = computeOrderTotals(lines);
    const updated: SalesOrder = {
      ...current,
      ...totals,
      lines,
    };

    dataset.orders = dataset.orders.map((item, idx) =>
      idx === orderIndex ? updated : item
    );
    storeIdempotencyResponse(idempotency.value, 200, updated);

    return HttpResponse.json(cloneSalesOrder(updated), { status: 200 });
  }),

  // =========================================================================
  // 5. POST /api/v1/sales-orders/:id/complete (BranchLocal, PosCashierOrAdmin)
  // =========================================================================
  http.post(
    '*/api/v1/sales-orders/:id/complete',
    async ({ params, request }) => {
      const runtimeError = checkBranchLocalWriteRuntime();
      if (runtimeError) {
        return runtimeError;
      }

      const auth = requirePosOrderWriteAccess(request);
      if (!auth.ok) {
        return auth.response;
      }

      const body: unknown = await request.json().catch(() => null);
      if (!isPlainRecord(body)) {
        return createErrorResponse(
          400,
          'MALFORMED_REQUEST',
          'Checkout request body must be a valid JSON object.',
          'mock-trace-sales-complete-malformed'
        );
      }

      const idempotency = parseIdempotencyKey(request, body);
      if (!idempotency.ok) {
        return idempotency.response;
      }

      const id = typeof params.id === 'string' ? params.id : '';
      const orderIndex = dataset.orders.findIndex(
        (item) => item.sales_order_id === id
      );
      const current = orderIndex >= 0 ? dataset.orders[orderIndex] : undefined;
      if (!current) {
        return createErrorResponse(
          404,
          'NOT_FOUND',
          'Sales order was not found.',
          'mock-trace-sales-order-not-found'
        );
      }

      if (!isActorAuthorizedForBranch(auth.actor, current.branch_id)) {
        return forbiddenBranchResponse(current.branch_id);
      }

      // Replay must run before state check so retries of an already-completed
      // order with the same Idempotency-Key & payload return the stored receipt.
      const replay = checkIdempotencyReplay(idempotency.value);
      if (replay) {
        return replay;
      }

      if (current.order_status !== 'DRAFT') {
        return createErrorResponse(
          409,
          'INVALID_STATE_TRANSITION',
          `Cannot complete a ${current.order_status} sales order.`,
          'mock-trace-sales-complete-invalid-state'
        );
      }

      const details: NormalizedApiErrorDetail[] = [];

      const rawCash = body.cash_tendered_amount;
      let cashTenderedAmount: number | null = null;
      if (!isFiniteNumber(rawCash) || rawCash <= 0) {
        details.push({
          field: 'cash_tendered_amount',
          issue: 'Cash tendered amount must be a finite number greater than 0.',
        });
      } else if (!hasAtMostTwoDecimals(rawCash)) {
        details.push({
          field: 'cash_tendered_amount',
          issue: 'Cash tendered amount may have at most 2 decimal places.',
        });
      } else if (rawCash + 1e-9 < current.estimated_grand_total) {
        details.push({
          field: 'cash_tendered_amount',
          issue: `Full cash payment is required (tendered ${rawCash.toFixed(2)} < due ${current.estimated_grand_total.toFixed(2)}).`,
        });
      } else {
        cashTenderedAmount = roundAwayFromZero(rawCash, 2);
      }

      const rawMethod = body.method;
      if (rawMethod !== undefined && !isPaymentMethod(rawMethod)) {
        details.push({
          field: 'method',
          issue: 'Payment method must be CASH.',
        });
      }

      let note: string | null = null;
      if (body.note !== undefined && body.note !== null) {
        if (typeof body.note !== 'string') {
          details.push({
            field: 'note',
            issue: 'Note must be a string or null.',
          });
        } else {
          const trimmed = body.note.trim();
          if (trimmed.length > 500) {
            details.push({
              field: 'note',
              issue: 'Note must be at most 500 characters.',
            });
          } else {
            note = trimmed.length > 0 ? trimmed : null;
          }
        }
      }

      if (details.length > 0 || cashTenderedAmount === null) {
        return createErrorResponse(
          422,
          'VALIDATION_ERROR',
          'Checkout validation failed.',
          'mock-trace-sales-complete-validation',
          details
        );
      }

      // Atomic FEFO stock check & allocation on a working clone.
      const now = new Date().toISOString();
      const businessDate = toOrgBusinessDate(now);
      const workingBalances = snapshotMockBalances();
      const shortageDetails: NormalizedApiErrorDetail[] = [];
      const allocatedSplitsByLineIndex = new Map<
        number,
        SaleIssueBatchSplit[]
      >();

      for (let i = 0; i < current.lines.length; i += 1) {
        const line = current.lines[i];
        if (!line) {
          continue;
        }
        const eligible = workingBalances
          .filter((balance) => {
            if (
              balance.branch_id !== current.branch_id ||
              balance.product_id !== line.product_id ||
              balance.available_qty_base <= 0
            ) {
              return false;
            }
            const loc = getMockInventoryLocations().find(
              (item) => item.location_id === balance.location_id
            );
            return isBalanceSellable(balance, loc, businessDate);
          })
          .sort(compareFefoLots);

        const totalAvailable = roundAwayFromZero(
          eligible.reduce((sum, lot) => sum + lot.available_qty_base, 0),
          4
        );

        if (totalAvailable + 1e-9 < line.quantity_base) {
          shortageDetails.push({
            field: `lines[${i}].quantity`,
            issue: `Insufficient sellable stock for ${line.product_sku ?? line.product_id}. Requested ${line.quantity_base}, available ${totalAvailable}.`,
          });
          continue;
        }

        let remaining = line.quantity_base;
        const splits: SaleIssueBatchSplit[] = [];

        for (const lot of eligible) {
          if (remaining <= 1e-9) {
            break;
          }
          const take = roundAwayFromZero(
            Math.min(remaining, lot.available_qty_base),
            4
          );
          if (take <= 0) {
            continue;
          }
          lot.on_hand_qty_base = roundAwayFromZero(
            lot.on_hand_qty_base - take,
            4
          );
          lot.available_qty_base = roundAwayFromZero(
            lot.available_qty_base - take,
            4
          );
          lot.row_version += 1;
          lot.updated_at = now;
          remaining = roundAwayFromZero(remaining - take, 4);

          splits.push({
            batch_id: lot.batch_id,
            batch_number: lot.batch_number,
            location_id: lot.location_id,
            location_code: lot.location_code,
            quantity_base: take,
            returned_qty_base: 0,
            unit_cost_base: lot.average_unit_cost,
          });
        }

        allocatedSplitsByLineIndex.set(i, splits);
      }

      if (shortageDetails.length > 0) {
        return createErrorResponse(
          409,
          'OUT_OF_STOCK',
          'Insufficient sellable stock to complete checkout.',
          'mock-trace-sales-complete-out-of-stock',
          shortageDetails
        );
      }

      const completedOrder: SalesOrder = {
        ...current,
        order_status: 'COMPLETED',
        completed_at: now,
      };
      dataset.orders = dataset.orders.map((item, idx) =>
        idx === orderIndex ? completedOrder : item
      );

      const invoiceId = nextUuid('aaaa');
      const invoiceNo = nextInvoiceNo(current.branch_id);
      const paymentId = nextUuid('cccc');
      const inventoryTxnId = nextUuid('dddd');
      const inventoryTxnNo = nextTransactionNo();
      const grandTotal = current.estimated_grand_total;
      const changeAmount = roundAwayFromZero(
        cashTenderedAmount - grandTotal,
        2
      );

      const invoiceLines: SalesInvoiceLine[] = [];
      const completedLines: CompletedSaleLine[] = [];
      const issueLines: InventoryTxnLine[] = [];

      for (let i = 0; i < current.lines.length; i += 1) {
        const orderLine = current.lines[i];
        if (!orderLine) {
          continue;
        }
        const splits = allocatedSplitsByLineIndex.get(i) ?? [];
        const totalCost = splits.reduce(
          (sum, split) => sum + split.quantity_base * split.unit_cost_base,
          0
        );
        const unitCostSnapshot =
          orderLine.quantity_base > 0
            ? roundAwayFromZero(totalCost / orderLine.quantity_base, 4)
            : 0;
        const netAmount = roundAwayFromZero(
          orderLine.entered_qty * orderLine.unit_price_snapshot -
            orderLine.discount_amount,
          2
        );
        const invoiceLineId = nextUuid('bbbb');

        dataset.saleIssueSplits.set(invoiceLineId, splits);
        for (const split of splits) {
          issueLines.push(
            stockMovementLine(orderLine, split, -split.quantity_base)
          );
        }

        invoiceLines.push({
          invoice_line_id: invoiceLineId,
          source_order_line_id: orderLine.order_line_id,
          product_id: orderLine.product_id,
          product_sku: orderLine.product_sku,
          product_name: orderLine.product_name,
          product_uom_id: orderLine.product_uom_id,
          uom_code: orderLine.uom_code,
          entered_qty: orderLine.entered_qty,
          conversion_snapshot: orderLine.conversion_snapshot,
          quantity_base: orderLine.quantity_base,
          unit_price_snapshot: orderLine.unit_price_snapshot,
          discount_amount: orderLine.discount_amount,
          tax_rate_snapshot: orderLine.tax_rate_snapshot,
          tax_amount: orderLine.tax_amount_snapshot,
          net_amount: netAmount,
          line_total: orderLine.line_total,
          unit_cost_snapshot: unitCostSnapshot,
        });

        completedLines.push({
          invoice_line_id: invoiceLineId,
          source_order_line_id: orderLine.order_line_id,
          product_id: orderLine.product_id,
          product_uom_id: orderLine.product_uom_id,
          entered_qty: orderLine.entered_qty,
          conversion_snapshot: orderLine.conversion_snapshot,
          quantity_base: orderLine.quantity_base,
          unit_price_snapshot: orderLine.unit_price_snapshot,
          discount_amount: orderLine.discount_amount,
          tax_rate_snapshot: orderLine.tax_rate_snapshot,
          tax_amount: orderLine.tax_amount_snapshot,
          net_amount: netAmount,
          line_total: orderLine.line_total,
          unit_cost_snapshot: unitCostSnapshot,
        });
      }

      const paymentDto: SalesPayment = {
        payment_id: paymentId,
        organization_id: ORGANIZATION_ID,
        branch_id: current.branch_id,
        invoice_id: invoiceId,
        received_by_employee_id: auth.actor.employee_id,
        amount_due: grandTotal,
        cash_tendered_amount: cashTenderedAmount,
        change_amount: changeAmount,
        method: 'CASH',
        idempotency_key: idempotency.value.effectiveKey,
        paid_at: now,
        note,
      };

      const paymentSummary: SalesInvoicePaymentSummary = {
        payment_id: paymentId,
        received_by_employee_id: auth.actor.employee_id,
        received_by_employee_name: resolveEmployeeDisplayName(
          auth.actor.employee_id
        ),
        amount_due: grandTotal,
        cash_tendered_amount: cashTenderedAmount,
        change_amount: changeAmount,
        method: 'CASH',
        paid_at: now,
        note,
      };

      const issuedInvoice: SalesInvoice = {
        invoice_id: invoiceId,
        organization_id: ORGANIZATION_ID,
        branch_id: current.branch_id,
        sales_order_id: current.sales_order_id,
        invoice_no: invoiceNo,
        status: 'ISSUED',
        currency_code: current.currency_code,
        subtotal: current.estimated_subtotal,
        discount_total: current.estimated_discount_total,
        tax_total: current.estimated_tax_total,
        grand_total: grandTotal,
        paid_amount: grandTotal,
        refunded_amount: 0,
        payment_status: 'PAID',
        issued_at: now,
        lines: invoiceLines,
        payments: [paymentSummary],
        refunds: [],
      };
      dataset.invoices = [issuedInvoice, ...dataset.invoices];

      const result: CompleteSalesOrderResult = {
        sales_order_id: completedOrder.sales_order_id,
        order_no: completedOrder.order_no,
        order_status: 'COMPLETED',
        completed_at: now,
        invoice_id: invoiceId,
        invoice_no: invoiceNo,
        invoice_status: 'ISSUED',
        payment_status: 'PAID',
        currency_code: completedOrder.currency_code,
        subtotal: issuedInvoice.subtotal,
        discount_total: issuedInvoice.discount_total,
        tax_total: issuedInvoice.tax_total,
        grand_total: issuedInvoice.grand_total,
        paid_amount: issuedInvoice.paid_amount,
        refunded_amount: 0,
        issued_at: now,
        payment: paymentDto,
        inventory_txn_id: inventoryTxnId,
        inventory_txn_no: inventoryTxnNo,
        lines: completedLines,
      };

      commitMockStock(workingBalances, [
        {
          inventory_txn_id: inventoryTxnId,
          transaction_no: inventoryTxnNo,
          transaction_type: 'SALE_ISSUE',
          organization_id: ORGANIZATION_ID,
          branch_id: current.branch_id,
          status: 'POSTED',
          created_by_employee_id: auth.actor.employee_id,
          reason_code: 'SALE',
          note,
          posted_at: now,
          reverses_inventory_txn_id: null,
          idempotency_key: idempotency.value.effectiveKey,
          lines: issueLines,
        },
      ]);
      storeIdempotencyResponse(idempotency.value, 200, result);
      return HttpResponse.json(result, { status: 200 });
    }
  ),

  // =========================================================================
  // 6. POST /api/v1/sales-orders/:id/cancel (BranchLocal, PosCashierOrAdmin)
  // =========================================================================
  http.post('*/api/v1/sales-orders/:id/cancel', async ({ params, request }) => {
    const runtimeError = checkBranchLocalWriteRuntime();
    if (runtimeError) {
      return runtimeError;
    }

    const auth = requirePosOrderWriteAccess(request);
    if (!auth.ok) {
      return auth.response;
    }

    const rawText = await request.text();
    let body: Record<string, unknown> = {};
    if (rawText.trim().length > 0) {
      let parsed: unknown;
      try {
        parsed = JSON.parse(rawText);
      } catch {
        return createErrorResponse(
          400,
          'MALFORMED_REQUEST',
          'Cancel request body must be valid JSON.',
          'mock-trace-sales-cancel-malformed'
        );
      }
      if (!isPlainRecord(parsed)) {
        return createErrorResponse(
          400,
          'MALFORMED_REQUEST',
          'Cancel request body must be a JSON object.',
          'mock-trace-sales-cancel-malformed'
        );
      }
      body = parsed;
    }

    const idempotency = parseIdempotencyKey(request, body);
    if (!idempotency.ok) {
      return idempotency.response;
    }

    const id = typeof params.id === 'string' ? params.id : '';
    const orderIndex = dataset.orders.findIndex(
      (item) => item.sales_order_id === id
    );
    const current = orderIndex >= 0 ? dataset.orders[orderIndex] : undefined;
    if (!current) {
      return createErrorResponse(
        404,
        'NOT_FOUND',
        'Sales order was not found.',
        'mock-trace-sales-order-not-found'
      );
    }

    if (!isActorAuthorizedForBranch(auth.actor, current.branch_id)) {
      return forbiddenBranchResponse(current.branch_id);
    }

    const replay = checkIdempotencyReplay(idempotency.value);
    if (replay) {
      return replay;
    }

    if (body.reason !== undefined && body.reason !== null) {
      if (typeof body.reason !== 'string' || body.reason.trim().length > 500) {
        return createErrorResponse(
          422,
          'VALIDATION_ERROR',
          'Invalid cancellation reason.',
          'mock-trace-sales-cancel-validation',
          [
            {
              field: 'reason',
              issue: 'Reason must be a string of at most 500 characters.',
            },
          ]
        );
      }
    }

    if (current.order_status !== 'DRAFT') {
      return createErrorResponse(
        409,
        'INVALID_STATE_TRANSITION',
        `Cannot cancel a ${current.order_status} sales order.`,
        'mock-trace-sales-cancel-invalid-state'
      );
    }

    const cancelled: SalesOrder = {
      ...current,
      order_status: 'CANCELLED',
    };
    dataset.orders = dataset.orders.map((item, idx) =>
      idx === orderIndex ? cancelled : item
    );

    storeIdempotencyResponse(idempotency.value, 200, cancelled);
    return HttpResponse.json(cloneSalesOrder(cancelled), { status: 200 });
  }),

  // =========================================================================
  // 7. GET /api/v1/sales-invoices (Both runtimes, SalesReadAccess)
  // =========================================================================
  http.get('*/api/v1/sales-invoices', ({ request }) => {
    const auth = requireSalesReadAccess(request);
    if (!auth.ok) {
      return auth.response;
    }

    const url = new URL(request.url);
    const details: NormalizedApiErrorDetail[] = [];

    const branchId = url.searchParams.get('branch_id')?.trim() ?? '';
    const invoiceNo = url.searchParams.get('invoice_no')?.trim() ?? '';
    const rawPaymentStatus =
      url.searchParams.get('payment_status')?.trim() ?? '';
    const rawFromDate = url.searchParams.get('from_date')?.trim() ?? '';
    const rawToDate = url.searchParams.get('to_date')?.trim() ?? '';

    if (invoiceNo.length > 40) {
      details.push({
        field: 'invoice_no',
        issue: 'Invoice number filter must be at most 40 characters.',
      });
    }

    let paymentStatusFilter: SalesPaymentStatus | null = null;
    if (rawPaymentStatus) {
      if (isPaymentStatus(rawPaymentStatus)) {
        paymentStatusFilter = rawPaymentStatus;
      } else {
        details.push({
          field: 'payment_status',
          issue:
            'Payment status must be PAID, PARTIALLY_REFUNDED, or REFUNDED.',
        });
      }
    }

    let fromMs: number | null = null;
    if (rawFromDate) {
      fromMs = parseTimestampBoundary(rawFromDate);
      if (fromMs === null) {
        details.push({
          field: 'from_date',
          issue: 'from_date must be a valid date-time with a time zone.',
        });
      }
    }

    let toMs: number | null = null;
    if (rawToDate) {
      toMs = parseTimestampBoundary(rawToDate);
      if (toMs === null) {
        details.push({
          field: 'to_date',
          issue: 'to_date must be a valid date-time with a time zone.',
        });
      }
    }

    const { page, pageSize } = validatePagination(url, details);

    if (details.length > 0) {
      return createErrorResponse(
        422,
        'VALIDATION_ERROR',
        'Invalid sales invoice list query parameters.',
        'mock-trace-sales-invoices-list-validation',
        details
      );
    }

    if (branchId && !isActorAuthorizedForBranch(auth.actor, branchId)) {
      return forbiddenBranchResponse(branchId);
    }

    const normalizedInvoiceNo = invoiceNo.toLowerCase();
    const filtered = dataset.invoices
      .filter((invoice) => {
        if (!isActorAuthorizedForBranch(auth.actor, invoice.branch_id)) {
          return false;
        }
        if (branchId && invoice.branch_id !== branchId) {
          return false;
        }
        if (
          normalizedInvoiceNo &&
          !invoice.invoice_no.toLowerCase().includes(normalizedInvoiceNo)
        ) {
          return false;
        }
        if (
          paymentStatusFilter !== null &&
          invoice.payment_status !== paymentStatusFilter
        ) {
          return false;
        }
        const issuedMs = Date.parse(invoice.issued_at);
        if (fromMs !== null && issuedMs < fromMs) {
          return false;
        }
        if (toMs !== null && issuedMs > toMs) {
          return false;
        }
        return true;
      })
      .sort((a, b) => Date.parse(b.issued_at) - Date.parse(a.issued_at))
      .map(toSalesInvoiceSummary);

    return HttpResponse.json(buildPagedResult(filtered, page, pageSize), {
      status: 200,
    });
  }),

  // =========================================================================
  // 8. GET /api/v1/sales-invoices/summary (Both runtimes, SalesReadAccess)
  //    MUST be registered BEFORE /api/v1/sales-invoices/:id
  // =========================================================================
  http.get('*/api/v1/sales-invoices/summary', ({ request }) => {
    const auth = requireSalesReadAccess(request);
    if (!auth.ok) {
      return auth.response;
    }

    const url = new URL(request.url);
    const details: NormalizedApiErrorDetail[] = [];

    const branchId = url.searchParams.get('branch_id')?.trim() ?? '';
    const invoiceNo = url.searchParams.get('invoice_no')?.trim() ?? '';
    const rawPaymentStatus =
      url.searchParams.get('payment_status')?.trim() ?? '';
    const rawFromDate = url.searchParams.get('from_date')?.trim() ?? '';
    const rawToDate = url.searchParams.get('to_date')?.trim() ?? '';

    if (branchId && !isValidUuid(branchId)) {
      details.push({
        field: 'branch_id',
        issue: 'branch_id must be a valid UUID.',
      });
    }

    if (invoiceNo.length > 40) {
      details.push({
        field: 'invoice_no',
        issue: 'Invoice number filter must be at most 40 characters.',
      });
    }

    let paymentStatusFilter: SalesPaymentStatus | null = null;
    if (rawPaymentStatus) {
      if (isPaymentStatus(rawPaymentStatus)) {
        paymentStatusFilter = rawPaymentStatus;
      } else {
        details.push({
          field: 'payment_status',
          issue:
            'Payment status must be PAID, PARTIALLY_REFUNDED, or REFUNDED.',
        });
      }
    }

    let fromMs: number | null = null;
    if (rawFromDate) {
      fromMs = parseTimestampBoundary(rawFromDate);
      if (fromMs === null) {
        details.push({
          field: 'from_date',
          issue: 'from_date must be a valid date-time with a time zone.',
        });
      }
    }

    let toMs: number | null = null;
    if (rawToDate) {
      toMs = parseTimestampBoundary(rawToDate);
      if (toMs === null) {
        details.push({
          field: 'to_date',
          issue: 'to_date must be a valid date-time with a time zone.',
        });
      }
    }

    if (fromMs !== null && toMs !== null && fromMs > toMs) {
      details.push({
        field: 'from_date',
        issue: 'from_date must be earlier than or equal to to_date.',
      });
    }

    if (details.length > 0) {
      return createErrorResponse(
        422,
        'VALIDATION_ERROR',
        'Invalid sales invoices summary query parameters.',
        'mock-trace-sales-invoices-summary-validation',
        details
      );
    }

    if (branchId && !isActorAuthorizedForBranch(auth.actor, branchId)) {
      return forbiddenBranchResponse(branchId);
    }

    const normalizedInvoiceNo = invoiceNo.toLowerCase();
    const matchingInvoices = dataset.invoices.filter((invoice) => {
      if (!isActorAuthorizedForBranch(auth.actor, invoice.branch_id)) {
        return false;
      }
      if (branchId && invoice.branch_id !== branchId) {
        return false;
      }
      if (
        normalizedInvoiceNo &&
        !invoice.invoice_no.toLowerCase().includes(normalizedInvoiceNo)
      ) {
        return false;
      }
      if (
        paymentStatusFilter !== null &&
        invoice.payment_status !== paymentStatusFilter
      ) {
        return false;
      }
      const issuedMs = Date.parse(invoice.issued_at);
      if (fromMs !== null && issuedMs < fromMs) {
        return false;
      }
      if (toMs !== null && issuedMs > toMs) {
        return false;
      }
      return true;
    });

    const matchingInvoiceIds = new Set(
      matchingInvoices.map((invoice) => invoice.invoice_id)
    );
    const hasInvoiceSpecificFilter =
      normalizedInvoiceNo.length > 0 || paymentStatusFilter !== null;

    const invoicesById = new Map<string, SalesInvoice>(
      dataset.invoices.map((invoice) => [invoice.invoice_id, invoice])
    );

    const matchingReturns = dataset.returns.filter((record) => {
      const ret = record.createDto;
      if (ret.status !== 'POSTED') {
        return false;
      }
      if (!isActorAuthorizedForBranch(auth.actor, ret.branch_id)) {
        return false;
      }
      if (branchId && ret.branch_id !== branchId) {
        return false;
      }
      if (hasInvoiceSpecificFilter && !matchingInvoiceIds.has(ret.invoice_id)) {
        return false;
      }
      const receivedMs = Date.parse(ret.received_at);
      if (fromMs !== null && receivedMs < fromMs) {
        return false;
      }
      if (toMs !== null && receivedMs > toMs) {
        return false;
      }
      return true;
    });

    let grossSales = 0;
    let totalSubtotal = 0;
    let totalDiscount = 0;
    let totalTax = 0;
    let totalPaid = 0;
    let totalRefunded = 0;

    for (const invoice of matchingInvoices) {
      grossSales += invoice.grand_total;
      totalSubtotal += invoice.subtotal;
      totalDiscount += invoice.discount_total;
      totalTax += invoice.tax_total;
      totalPaid += invoice.paid_amount;
      totalRefunded += invoice.refunded_amount;
    }

    grossSales = roundAwayFromZero(grossSales, 2);
    totalSubtotal = roundAwayFromZero(totalSubtotal, 2);
    totalDiscount = roundAwayFromZero(totalDiscount, 2);
    totalTax = roundAwayFromZero(totalTax, 2);
    totalPaid = roundAwayFromZero(totalPaid, 2);
    totalRefunded = roundAwayFromZero(totalRefunded, 2);
    const netSales = roundAwayFromZero(grossSales - totalRefunded, 2);

    let pendingRefundReturnsCount = 0;
    let pendingRefundAmountRaw = 0;

    for (const record of matchingReturns) {
      if (record.createDto.refund_status !== 'NOT_REFUNDED') {
        continue;
      }
      pendingRefundReturnsCount += 1;
      const parentInvoice = invoicesById.get(record.createDto.invoice_id);
      for (const retLine of record.createDto.lines) {
        if (retLine.refund_amount > 0) {
          pendingRefundAmountRaw += retLine.refund_amount;
        } else if (parentInvoice) {
          const invoiceLine = parentInvoice.lines.find(
            (line) => line.invoice_line_id === retLine.invoice_line_id
          );
          if (invoiceLine && invoiceLine.quantity_base > 0) {
            pendingRefundAmountRaw +=
              (invoiceLine.line_total * retLine.quantity_base) /
              invoiceLine.quantity_base;
          }
        }
      }
    }

    const summary: SalesInvoicesSummary = {
      currency_code: MOCK_CURRENCY_CODE,
      invoice_count: matchingInvoices.length,
      gross_sales: grossSales,
      total_subtotal: totalSubtotal,
      total_discount: totalDiscount,
      total_tax: totalTax,
      total_paid: totalPaid,
      total_refunded: totalRefunded,
      net_sales: netSales,
      returns_count: matchingReturns.length,
      pending_refund_returns_count: pendingRefundReturnsCount,
      pending_refund_amount: roundAwayFromZero(pendingRefundAmountRaw, 2),
    };

    return HttpResponse.json(summary, { status: 200 });
  }),

  // =========================================================================
  // 9. GET /api/v1/sales-invoices/:id (Both runtimes, SalesReadAccess)
  // =========================================================================
  http.get('*/api/v1/sales-invoices/:id', ({ params, request }) => {
    const auth = requireSalesReadAccess(request);
    if (!auth.ok) {
      return auth.response;
    }

    const id = typeof params.id === 'string' ? params.id : '';
    const invoice = dataset.invoices.find((item) => item.invoice_id === id);
    if (!invoice) {
      return createErrorResponse(
        404,
        'NOT_FOUND',
        'Sales invoice was not found.',
        'mock-trace-sales-invoice-not-found'
      );
    }

    if (!isActorAuthorizedForBranch(auth.actor, invoice.branch_id)) {
      return forbiddenBranchResponse(invoice.branch_id);
    }

    return HttpResponse.json(cloneSalesInvoice(invoice), { status: 200 });
  }),

  // =========================================================================
  // 9. POST /api/v1/sales-returns (BranchLocal only, SalesReturnWriteAccess)
  // =========================================================================
  http.post('*/api/v1/sales-returns', async ({ request }) => {
    const runtimeError = checkBranchLocalWriteRuntime();
    if (runtimeError) {
      return runtimeError;
    }

    const auth = requireSalesReturnWriteAccess(request);
    if (!auth.ok) {
      return auth.response;
    }

    const body: unknown = await request.json().catch(() => null);
    if (!isPlainRecord(body)) {
      return createErrorResponse(
        400,
        'MALFORMED_REQUEST',
        'Sales return request body must be a valid JSON object.',
        'mock-trace-sales-return-malformed'
      );
    }

    const idempotency = parseIdempotencyKey(request, body);
    if (!idempotency.ok) {
      return idempotency.response;
    }

    const invoiceId = readTrimmedString(body.invoice_id);
    if (!invoiceId) {
      return createErrorResponse(
        422,
        'VALIDATION_ERROR',
        'Sales return validation failed.',
        'mock-trace-sales-return-validation',
        [{ field: 'invoice_id', issue: 'Invoice ID is required.' }]
      );
    }

    const invoiceIndex = dataset.invoices.findIndex(
      (item) => item.invoice_id === invoiceId
    );
    const invoice =
      invoiceIndex >= 0 ? dataset.invoices[invoiceIndex] : undefined;
    if (!invoice) {
      return createErrorResponse(
        404,
        'NOT_FOUND',
        'Sales invoice was not found.',
        'mock-trace-sales-return-invoice-not-found'
      );
    }

    if (!isActorAuthorizedForBranch(auth.actor, invoice.branch_id)) {
      return forbiddenBranchResponse(invoice.branch_id);
    }

    const replay = checkIdempotencyReplay(idempotency.value);
    if (replay) {
      return replay;
    }

    const details: NormalizedApiErrorDetail[] = [];

    const rawReasonCode =
      typeof body.reason_code === 'string' ? body.reason_code : '';
    const reasonCode = readTrimmedString(body.reason_code);
    if (!reasonCode) {
      details.push({
        field: 'reason_code',
        issue: 'Reason code is required.',
      });
    } else if (rawReasonCode.length > 40 || reasonCode.length > 40) {
      details.push({
        field: 'reason_code',
        issue: 'Reason code must be at most 40 characters.',
      });
    }

    if (
      body.refund_method !== undefined &&
      !isPaymentMethod(body.refund_method)
    ) {
      details.push({
        field: 'refund_method',
        issue: 'Refund method must be CASH.',
      });
    }

    let issueCashRefund = true;
    if (body.issue_cash_refund !== undefined) {
      if (typeof body.issue_cash_refund !== 'boolean') {
        details.push({
          field: 'issue_cash_refund',
          issue: 'issue_cash_refund must be a boolean.',
        });
      } else {
        issueCashRefund = body.issue_cash_refund;
      }
    }

    let approvedByEmployeeId: string | null = null;
    if (
      body.approved_by_employee_id !== undefined &&
      body.approved_by_employee_id !== null
    ) {
      if (typeof body.approved_by_employee_id !== 'string') {
        details.push({
          field: 'approved_by_employee_id',
          issue: 'Approver employee ID must be a UUID string or null.',
        });
      } else {
        const trimmedApprover = body.approved_by_employee_id.trim();
        approvedByEmployeeId =
          trimmedApprover.length > 0 ? trimmedApprover : null;
      }
    }

    // 14-day return window in Organization IANA timezone (Africa/Cairo)
    const nowDate = new Date();
    const nowIso = nowDate.toISOString();
    const currentBusinessDate = toOrgBusinessDate(nowDate);
    const issuedBusinessDate = toOrgBusinessDate(invoice.issued_at);
    const daysElapsed = daysBetweenBusinessDates(
      issuedBusinessDate,
      currentBusinessDate
    );

    if (daysElapsed > RETURN_WINDOW_DAYS) {
      details.push({
        field: 'invoice_id',
        issue: `Sales return window of ${RETURN_WINDOW_DAYS} days has expired.`,
      });
    }

    // Distinct self-approval check (422) vs unauthorized approver (403)
    if (
      approvedByEmployeeId !== null &&
      approvedByEmployeeId === auth.actor.employee_id
    ) {
      details.push({
        field: 'approved_by_employee_id',
        issue: 'Approver must be a different employee from the receiver.',
      });
    }

    interface ParsedReturnLineInput {
      lineIndex: number;
      invoiceLine: SalesInvoiceLine;
      quantityBase: number;
      disposition: ReturnDisposition;
    }

    const parsedLines: ParsedReturnLineInput[] = [];
    if (!Array.isArray(body.lines)) {
      details.push({
        field: 'lines',
        issue: 'Lines must be an array with 1 to 200 items.',
      });
    } else if (body.lines.length < 1 || body.lines.length > MAX_RETURN_LINES) {
      details.push({
        field: 'lines',
        issue: `Sales return must contain between 1 and ${MAX_RETURN_LINES} lines.`,
      });
    } else {
      // Compute prior returned quantity & refunded amount per invoice_line_id.
      const runningReturnedQtyByLine = new Map<string, number>();
      for (const existingRet of dataset.returns) {
        if (
          existingRet.createDto.invoice_id !== invoice.invoice_id ||
          existingRet.createDto.status !== 'POSTED'
        ) {
          continue;
        }
        for (const retLine of existingRet.createDto.lines) {
          const prev =
            runningReturnedQtyByLine.get(retLine.invoice_line_id) ?? 0;
          runningReturnedQtyByLine.set(
            retLine.invoice_line_id,
            roundAwayFromZero(prev + retLine.quantity_base, 4)
          );
        }
      }

      for (let i = 0; i < body.lines.length; i += 1) {
        const rawLine = body.lines[i];
        const prefix = `lines[${i}]`;
        if (!isPlainRecord(rawLine)) {
          details.push({
            field: prefix,
            issue: 'Return line must be a JSON object.',
          });
          continue;
        }

        const invoiceLineId = readTrimmedString(rawLine.invoice_line_id);
        const rawQtyBase = rawLine.quantity_base;
        const rawEnteredUomId = rawLine.entered_uom_id;
        const rawEnteredQty = rawLine.entered_qty;
        const disposition = rawLine.disposition;

        const hasQtyBase = rawQtyBase !== undefined && rawQtyBase !== null;
        const hasEnteredUom =
          rawEnteredUomId !== undefined && rawEnteredUomId !== null;
        const hasEnteredQty =
          rawEnteredQty !== undefined && rawEnteredQty !== null;

        let lineValid = true;
        const invoiceLine = invoice.lines.find(
          (candidate) => candidate.invoice_line_id === invoiceLineId
        );
        if (!invoiceLineId || !invoiceLine) {
          details.push({
            field: `${prefix}.invoice_line_id`,
            issue: 'Invoice line was not found on this invoice.',
          });
          lineValid = false;
        }

        let qtyBase: number | null = null;
        if (hasQtyBase && (hasEnteredUom || hasEnteredQty)) {
          details.push({
            field: `${prefix}.quantity_base`,
            issue:
              'Specify either quantity_base or entered_uom_id with entered_qty, not both.',
          });
          lineValid = false;
        } else if (hasQtyBase) {
          if (!isFiniteNumber(rawQtyBase) || rawQtyBase <= 0) {
            details.push({
              field: `${prefix}.quantity_base`,
              issue: 'Quantity base must be a finite number greater than 0.',
            });
            lineValid = false;
          } else {
            qtyBase = rawQtyBase;
          }
        } else if (hasEnteredUom || hasEnteredQty) {
          const enteredUomId = readTrimmedString(rawEnteredUomId);
          if (!enteredUomId) {
            details.push({
              field: `${prefix}.entered_uom_id`,
              issue:
                'Entered UOM ID is required when returning by entered unit.',
            });
            lineValid = false;
          }
          if (
            !isFiniteNumber(rawEnteredQty) ||
            rawEnteredQty <= 0 ||
            !Number.isInteger(rawEnteredQty)
          ) {
            details.push({
              field: `${prefix}.entered_qty`,
              issue: 'Entered quantity must be a positive integer.',
            });
            lineValid = false;
          }
          if (
            lineValid &&
            invoiceLine &&
            enteredUomId &&
            isFiniteNumber(rawEnteredQty)
          ) {
            const { uom } = resolveCatalogProductAndUom(
              invoiceLine.product_id,
              enteredUomId
            );
            if (
              !uom ||
              (!uom.is_active &&
                uom.product_uom_id !== invoiceLine.product_uom_id)
            ) {
              details.push({
                field: `${prefix}.entered_uom_id`,
                issue:
                  'Entered UOM must belong to the invoice line product and be active (or match the originally sold UOM).',
              });
              lineValid = false;
            } else {
              qtyBase = roundAwayFromZero(
                rawEnteredQty * uom.conversion_to_base,
                4
              );
            }
          }
        } else {
          details.push({
            field: `${prefix}.quantity_base`,
            issue: 'Quantity base must be a finite number greater than 0.',
          });
          lineValid = false;
        }

        if (!isSalesReturnDisposition(disposition)) {
          details.push({
            field: `${prefix}.disposition`,
            issue: 'Disposition must be RESTOCK, QUARANTINE, or SCRAP.',
          });
          lineValid = false;
        }

        if (
          !lineValid ||
          !invoiceLine ||
          qtyBase === null ||
          !isSalesReturnDisposition(disposition)
        ) {
          continue;
        }

        const priorQty =
          runningReturnedQtyByLine.get(invoiceLine.invoice_line_id) ?? 0;
        const nextQty = roundAwayFromZero(priorQty + qtyBase, 4);
        if (nextQty > invoiceLine.quantity_base + 1e-9) {
          const remaining = roundAwayFromZero(
            Math.max(0, invoiceLine.quantity_base - priorQty),
            4
          );
          details.push({
            field: `${prefix}.quantity_base`,
            issue: `Return quantity (${qtyBase}) exceeds remaining returnable quantity (${remaining}).`,
          });
          continue;
        }

        runningReturnedQtyByLine.set(invoiceLine.invoice_line_id, nextQty);
        parsedLines.push({
          lineIndex: i,
          invoiceLine,
          quantityBase: qtyBase,
          disposition,
        });
      }
    }

    if (details.length > 0) {
      return createErrorResponse(
        422,
        'VALIDATION_ERROR',
        'Sales return validation failed.',
        'mock-trace-sales-return-validation',
        details
      );
    }

    // Check active Admin/Pharmacist branch-authorized approver (403 FORBIDDEN).
    let approvedByEmployeeName: string | null = null;
    if (approvedByEmployeeId !== null) {
      const approver = findSalesEmployee(approvedByEmployeeId);
      const isAuthorizedApprover =
        approver !== undefined &&
        approver.is_active &&
        (approver.role === 'Admin' || approver.role === 'Pharmacist') &&
        (approver.branch_scope === 'ALL' ||
          approver.branch_ids.includes(invoice.branch_id));
      if (!isAuthorizedApprover) {
        return createErrorResponse(
          403,
          'FORBIDDEN',
          'Approver must be an active Admin or Pharmacist authorized for this branch.',
          'mock-trace-sales-return-approver-forbidden',
          [
            {
              field: 'approved_by_employee_id',
              issue:
                'Approver must be an active Admin or Pharmacist authorized for the invoice branch.',
            },
          ]
        );
      }
      approvedByEmployeeName = approver.full_name;
    }

    // Track cumulative returned qty & refunded amount per invoice line for §8.9.12 cent-residual refunds.
    const priorReturnedQtyMap = new Map<string, number>();
    const priorRefundedAmountMap = new Map<string, number>();
    for (const existingRet of dataset.returns) {
      if (
        existingRet.createDto.invoice_id !== invoice.invoice_id ||
        existingRet.createDto.status !== 'POSTED'
      ) {
        continue;
      }
      for (const retLine of existingRet.createDto.lines) {
        priorReturnedQtyMap.set(
          retLine.invoice_line_id,
          roundAwayFromZero(
            (priorReturnedQtyMap.get(retLine.invoice_line_id) ?? 0) +
              retLine.quantity_base,
            4
          )
        );
        priorRefundedAmountMap.set(
          retLine.invoice_line_id,
          roundAwayFromZero(
            (priorRefundedAmountMap.get(retLine.invoice_line_id) ?? 0) +
              retLine.refund_amount,
            2
          )
        );
      }
    }

    // Work on cloned stock balances and cloned batch splits for atomicity.
    const workingBalances = snapshotMockBalances();
    const workingSplits = new Map<string, SaleIssueBatchSplit[]>();
    for (const [lineId, splits] of dataset.saleIssueSplits.entries()) {
      workingSplits.set(
        lineId,
        splits.map((split) => ({ ...split }))
      );
    }

    const receiptLines: InventoryTxnLine[] = [];
    const scrapLines: InventoryTxnLine[] = [];
    const createLines: SalesReturnLine[] = [];
    const detailLines: SalesReturnLineDetail[] = [];

    for (const entry of parsedLines) {
      const { invoiceLine, quantityBase, disposition } = entry;
      const priorQty =
        priorReturnedQtyMap.get(invoiceLine.invoice_line_id) ?? 0;
      const priorRefunded =
        priorRefundedAmountMap.get(invoiceLine.invoice_line_id) ?? 0;
      const nextCumulativeQty = roundAwayFromZero(priorQty + quantityBase, 4);

      let lineRefund = 0;
      if (issueCashRefund) {
        const remainingRefundable = roundAwayFromZero(
          Math.max(0, invoiceLine.line_total - priorRefunded),
          2
        );
        if (Math.abs(nextCumulativeQty - invoiceLine.quantity_base) <= 1e-6) {
          lineRefund = remainingRefundable;
        } else {
          const proportional = roundAwayFromZero(
            (invoiceLine.line_total * quantityBase) / invoiceLine.quantity_base,
            2
          );
          lineRefund = Math.min(proportional, remainingRefundable);
        }
      }

      priorReturnedQtyMap.set(invoiceLine.invoice_line_id, nextCumulativeQty);
      priorRefundedAmountMap.set(
        invoiceLine.invoice_line_id,
        roundAwayFromZero(priorRefunded + lineRefund, 2)
      );

      // Allocate across original SALE_ISSUE batch splits.
      const lineSplits = workingSplits.get(invoiceLine.invoice_line_id) ?? [];
      let qtyRemaining = quantityBase;
      const allocatedSlices: Array<{
        split: SaleIssueBatchSplit;
        qty: number;
      }> = [];

      for (const split of lineSplits) {
        if (qtyRemaining <= 1e-9) {
          break;
        }
        const availToReturn = roundAwayFromZero(
          split.quantity_base - split.returned_qty_base,
          4
        );
        if (availToReturn <= 1e-9) {
          continue;
        }
        const sliceQty = roundAwayFromZero(
          Math.min(qtyRemaining, availToReturn),
          4
        );
        split.returned_qty_base = roundAwayFromZero(
          split.returned_qty_base + sliceQty,
          4
        );
        qtyRemaining = roundAwayFromZero(qtyRemaining - sliceQty, 4);
        allocatedSlices.push({ split, qty: sliceQty });
      }

      // Distribute lineRefund across slices assigning any residual cent to the last slice.
      let allocatedRefundSoFar = 0;
      const catalogProduct = dataset.catalog.find(
        (prod) => prod.product_id === invoiceLine.product_id
      );

      for (let s = 0; s < allocatedSlices.length; s += 1) {
        const slice = allocatedSlices[s];
        if (!slice) {
          continue;
        }
        const isLastSlice = s === allocatedSlices.length - 1;
        const sliceRefund = !issueCashRefund
          ? 0
          : isLastSlice
            ? roundAwayFromZero(lineRefund - allocatedRefundSoFar, 2)
            : roundAwayFromZero((lineRefund * slice.qty) / quantityBase, 2);
        allocatedRefundSoFar = roundAwayFromZero(
          allocatedRefundSoFar + sliceRefund,
          2
        );

        const destLocation = findBranchDestinationLocation(
          invoice.branch_id,
          disposition,
          slice.split.location_id
        );
        if (!destLocation) {
          return createErrorResponse(
            409,
            'CONFLICT',
            `No active ${disposition} destination location configured for branch.`,
            'mock-trace-sales-return-missing-location'
          );
        }

        // Transaction 1: SALES_RETURN_IN (+qty at original sale unit_cost_base)
        applyReturnStockDelta(workingBalances, {
          branchId: invoice.branch_id,
          product: catalogProduct,
          fallbackSku: invoiceLine.product_sku ?? 'UNKNOWN',
          fallbackName: invoiceLine.product_name ?? 'Unknown Product',
          location: destLocation,
          batchId: slice.split.batch_id,
          batchNumber: slice.split.batch_number,
          qtyDeltaBase: slice.qty,
          unitCostBase: slice.split.unit_cost_base,
          now: nowIso,
          businessDate: currentBusinessDate,
        });

        // Transaction 2: SCRAP_OUT (-qty leaving scrap location ending balance at 0)
        if (disposition === 'SCRAP') {
          applyReturnStockDelta(workingBalances, {
            branchId: invoice.branch_id,
            product: catalogProduct,
            fallbackSku: invoiceLine.product_sku ?? 'UNKNOWN',
            fallbackName: invoiceLine.product_name ?? 'Unknown Product',
            location: destLocation,
            batchId: slice.split.batch_id,
            batchNumber: slice.split.batch_number,
            qtyDeltaBase: -slice.qty,
            unitCostBase: slice.split.unit_cost_base,
            now: nowIso,
            businessDate: currentBusinessDate,
          });
        }

        receiptLines.push(
          stockMovementLine(
            invoiceLine,
            slice.split,
            slice.qty,
            destLocation.location_id
          )
        );
        if (disposition === 'SCRAP') {
          scrapLines.push(
            stockMovementLine(
              invoiceLine,
              slice.split,
              -slice.qty,
              destLocation.location_id
            )
          );
        }
        const returnLineId = nextUuid('eeee');
        createLines.push({
          return_line_id: returnLineId,
          invoice_line_id: invoiceLine.invoice_line_id,
          product_id: invoiceLine.product_id,
          batch_id: slice.split.batch_id,
          destination_location_id: destLocation.location_id,
          quantity_base: slice.qty,
          refund_amount: sliceRefund,
          disposition,
        });

        detailLines.push({
          return_line_id: returnLineId,
          invoice_line_id: invoiceLine.invoice_line_id,
          product_id: invoiceLine.product_id,
          product_sku: invoiceLine.product_sku,
          product_name: invoiceLine.product_name,
          batch_id: slice.split.batch_id,
          batch_number: slice.split.batch_number,
          destination_location_id: destLocation.location_id,
          destination_location_code: destLocation.location_code,
          quantity_base: slice.qty,
          refund_amount: sliceRefund,
          disposition,
        });
      }
    }

    const totalRefundAmount = issueCashRefund
      ? roundAwayFromZero(
          createLines.reduce((sum, line) => sum + line.refund_amount, 0),
          2
        )
      : 0;

    const returnId = nextUuid('eeee');
    const returnNo = nextReturnNo(invoice.branch_id);
    const returnStockTxnId = nextUuid('dddd');
    const returnStockTxnNo = nextTransactionNo();
    const scrapOutTxnId = scrapLines.length > 0 ? nextUuid('dddd') : null;
    const scrapOutTxnNo = scrapOutTxnId !== null ? nextTransactionNo() : null;

    const stockMovements: SalesReturnStockMovement[] = [
      {
        inventory_txn_id: returnStockTxnId,
        transaction_no: returnStockTxnNo,
        transaction_type: 'SALES_RETURN_IN',
        status: 'POSTED',
        posted_at: nowIso,
      },
    ];
    if (scrapOutTxnId !== null && scrapOutTxnNo !== null) {
      stockMovements.push({
        inventory_txn_id: scrapOutTxnId,
        transaction_no: scrapOutTxnNo,
        transaction_type: 'SCRAP_OUT',
        status: 'POSTED',
        posted_at: nowIso,
      });
    }

    const transactions: InventoryTxn[] = stockMovements.map((movement) => ({
      ...movement,
      organization_id: ORGANIZATION_ID,
      branch_id: invoice.branch_id,
      created_by_employee_id: auth.actor.employee_id,
      reason_code: reasonCode,
      note: null,
      reverses_inventory_txn_id: null,
      idempotency_key: idempotency.value.effectiveKey,
      lines:
        movement.transaction_type === 'SCRAP_OUT' ? scrapLines : receiptLines,
    }));
    const receivedByName = resolveEmployeeDisplayName(auth.actor.employee_id);
    let refundDto: SalesRefund | null = null;
    const detailRefunds: SalesReturnRefundSummary[] = [];

    if (issueCashRefund) {
      const refundId = nextUuid('ffff');
      refundDto = {
        refund_id: refundId,
        sales_return_id: returnId,
        invoice_id: invoice.invoice_id,
        branch_id: invoice.branch_id,
        processed_by_employee_id: auth.actor.employee_id,
        amount: totalRefundAmount,
        method: 'CASH',
        idempotency_key: idempotency.value.effectiveKey,
        refunded_at: nowIso,
      };
      detailRefunds.push({
        refund_id: refundId,
        processed_by_employee_id: auth.actor.employee_id,
        processed_by_employee_name: receivedByName,
        amount: totalRefundAmount,
        method: 'CASH',
        refunded_at: nowIso,
      });

      const nextRefundedAmount = roundAwayFromZero(
        invoice.refunded_amount + totalRefundAmount,
        2
      );
      const nextPaymentStatus: SalesPaymentStatus =
        nextRefundedAmount + 1e-6 >= invoice.paid_amount
          ? 'REFUNDED'
          : 'PARTIALLY_REFUNDED';
      const invoiceRefundEntry: SalesInvoiceRefundSummary = {
        refund_id: refundId,
        sales_return_id: returnId,
        processed_by_employee_id: auth.actor.employee_id,
        processed_by_employee_name: receivedByName,
        amount: totalRefundAmount,
        method: 'CASH',
        refunded_at: nowIso,
      };

      const updatedInvoice: SalesInvoice = {
        ...invoice,
        refunded_amount: nextRefundedAmount,
        payment_status: nextPaymentStatus,
        refunds: [...invoice.refunds, invoiceRefundEntry],
      };
      dataset.invoices = dataset.invoices.map((item, idx) =>
        idx === invoiceIndex ? updatedInvoice : item
      );
    }

    const refundStatus = issueCashRefund ? 'REFUNDED' : 'NOT_REFUNDED';

    const createDto: SalesReturn = {
      return_id: returnId,
      organization_id: ORGANIZATION_ID,
      branch_id: invoice.branch_id,
      invoice_id: invoice.invoice_id,
      return_no: returnNo,
      status: 'POSTED',
      reason_code: reasonCode,
      received_by_employee_id: auth.actor.employee_id,
      approved_by_employee_id: approvedByEmployeeId,
      refund_amount: totalRefundAmount,
      refund_status: refundStatus,
      idempotency_key: idempotency.value.effectiveKey,
      received_at: nowIso,
      return_stock_txn_id: returnStockTxnId,
      scrap_out_txn_id: scrapOutTxnId,
      refund: refundDto,
      lines: createLines,
    };

    const detailDto: SalesReturnDetail = {
      return_id: returnId,
      organization_id: ORGANIZATION_ID,
      branch_id: invoice.branch_id,
      invoice_id: invoice.invoice_id,
      invoice_no: invoice.invoice_no,
      return_no: returnNo,
      status: 'POSTED',
      reason_code: reasonCode,
      received_by_employee_id: auth.actor.employee_id,
      received_by_employee_name: receivedByName,
      approved_by_employee_id: approvedByEmployeeId,
      approved_by_employee_name: approvedByEmployeeName,
      refund_amount: totalRefundAmount,
      refund_status: refundStatus,
      idempotency_key: idempotency.value.effectiveKey,
      received_at: nowIso,
      lines: detailLines,
      stock_movements: stockMovements,
      refunds: detailRefunds,
    };

    dataset.returns = [{ createDto, detailDto }, ...dataset.returns];
    const locationHeader = `/api/v1/sales-returns/${createDto.return_id}`;
    dataset.saleIssueSplits = workingSplits;
    commitMockStock(workingBalances, transactions);
    storeIdempotencyResponse(idempotency.value, 201, createDto, locationHeader);

    return HttpResponse.json(cloneSalesReturn(createDto), {
      status: 201,
      headers: { Location: locationHeader },
    });
  }),

  // =========================================================================
  // 10. GET /api/v1/sales-returns (Both runtimes, SalesReadAccess)
  // =========================================================================
  http.get('*/api/v1/sales-returns', ({ request }) => {
    const auth = requireSalesReadAccess(request);
    if (!auth.ok) {
      return auth.response;
    }

    const url = new URL(request.url);
    const details: NormalizedApiErrorDetail[] = [];

    const branchId = url.searchParams.get('branch_id')?.trim() ?? '';
    const invoiceId =
      url.searchParams.get('invoice_id')?.trim().toLowerCase() ?? '';
    if (invoiceId && !isValidUuid(invoiceId)) {
      details.push({
        field: 'invoice_id',
        issue: 'InvoiceId must be a non-empty GUID when provided.',
      });
    }
    const rawFromDate = url.searchParams.get('from_date')?.trim() ?? '';
    const rawToDate = url.searchParams.get('to_date')?.trim() ?? '';

    let fromMs: number | null = null;
    if (rawFromDate) {
      fromMs = parseTimestampBoundary(rawFromDate);
      if (fromMs === null) {
        details.push({
          field: 'from_date',
          issue: 'from_date must be a valid date-time with a time zone.',
        });
      }
    }

    let toMs: number | null = null;
    if (rawToDate) {
      toMs = parseTimestampBoundary(rawToDate);
      if (toMs === null) {
        details.push({
          field: 'to_date',
          issue: 'to_date must be a valid date-time with a time zone.',
        });
      }
    }

    if (fromMs !== null && toMs !== null && fromMs > toMs) {
      details.push({
        field: 'to_date',
        issue: 'ToDate must be greater than or equal to FromDate.',
      });
    }
    const { page, pageSize } = validatePagination(url, details);

    if (details.length > 0) {
      return createErrorResponse(
        422,
        'VALIDATION_ERROR',
        'Invalid sales return list query parameters.',
        'mock-trace-sales-returns-list-validation',
        details
      );
    }

    if (branchId && !isActorAuthorizedForBranch(auth.actor, branchId)) {
      return forbiddenBranchResponse(branchId);
    }

    const filtered = dataset.returns
      .filter((record) => {
        const ret = record.detailDto;
        if (!isActorAuthorizedForBranch(auth.actor, ret.branch_id)) {
          return false;
        }
        if (branchId && ret.branch_id !== branchId) {
          return false;
        }
        if (invoiceId && ret.invoice_id !== invoiceId) {
          return false;
        }
        const receivedMs = Date.parse(ret.received_at);
        if (fromMs !== null && receivedMs < fromMs) {
          return false;
        }
        if (toMs !== null && receivedMs > toMs) {
          return false;
        }
        return true;
      })
      .sort(
        (a, b) =>
          Date.parse(b.detailDto.received_at) -
          Date.parse(a.detailDto.received_at)
      )
      .map((record) => toSalesReturnSummary(record.detailDto));

    return HttpResponse.json(buildPagedResult(filtered, page, pageSize), {
      status: 200,
    });
  }),

  // =========================================================================
  // 12. GET /api/v1/sales-returns/eligible-approvers (Both runtimes, SalesReadAccess)
  //     MUST be registered BEFORE /api/v1/sales-returns/:id
  // =========================================================================
  http.get('*/api/v1/sales-returns/eligible-approvers', ({ request }) => {
    const auth = requireSalesReadAccess(request);
    if (!auth.ok) {
      return auth.response;
    }

    const url = new URL(request.url);
    const branchId = url.searchParams.get('branch_id')?.trim() ?? '';
    if (!branchId || !isValidUuid(branchId)) {
      return createErrorResponse(
        422,
        'VALIDATION_ERROR',
        'Invalid eligible approvers query parameters.',
        'mock-trace-sales-return-approvers-validation',
        [
          {
            field: 'branch_id',
            issue: 'A valid branch_id UUID is required.',
          },
        ]
      );
    }

    if (!isActorAuthorizedForBranch(auth.actor, branchId)) {
      return forbiddenBranchResponse(branchId);
    }

    const eligible: EligibleReturnApprover[] = MOCK_SALES_EMPLOYEES.filter(
      (employee) =>
        employee.is_active &&
        (employee.role === 'Admin' || employee.role === 'Pharmacist') &&
        (employee.branch_scope === 'ALL' ||
          employee.branch_ids.includes(branchId)) &&
        employee.employee_id !== auth.actor.employee_id
    )
      .sort(
        (left, right) =>
          left.full_name.localeCompare(right.full_name) ||
          left.employee_id.localeCompare(right.employee_id)
      )
      .map((employee) => ({
        employee_id: employee.employee_id,
        full_name: employee.full_name,
        role: employee.role,
        job_title: resolveEmployeeJobTitle(employee),
      }));

    return HttpResponse.json(eligible, { status: 200 });
  }),

  // =========================================================================
  // 13. GET /api/v1/sales-returns/:id (Both runtimes, SalesReadAccess)
  // =========================================================================
  http.get('*/api/v1/sales-returns/:id', ({ params, request }) => {
    const auth = requireSalesReadAccess(request);
    if (!auth.ok) {
      return auth.response;
    }

    const id = typeof params.id === 'string' ? params.id : '';
    const record = dataset.returns.find(
      (item) => item.detailDto.return_id === id
    );
    if (!record) {
      return createErrorResponse(
        404,
        'NOT_FOUND',
        'Sales return was not found.',
        'mock-trace-sales-return-not-found'
      );
    }

    if (!isActorAuthorizedForBranch(auth.actor, record.detailDto.branch_id)) {
      return forbiddenBranchResponse(record.detailDto.branch_id);
    }

    return HttpResponse.json(cloneSalesReturnDetail(record.detailDto), {
      status: 200,
    });
  }),

  // =========================================================================
  // 14. POST /api/v1/sales-returns/:id/refund (BranchLocal only, SalesReturnWriteAccess)
  // =========================================================================
  http.post(
    '*/api/v1/sales-returns/:id/refund',
    async ({ params, request }) => {
      const runtimeError = checkBranchLocalWriteRuntime();
      if (runtimeError) {
        return runtimeError;
      }

      const auth = requireSalesReturnWriteAccess(request);
      if (!auth.ok) {
        return auth.response;
      }

      const rawText = await request.text();
      let body: Record<string, unknown> = {};
      if (rawText.trim().length > 0) {
        let parsed: unknown;
        try {
          parsed = JSON.parse(rawText);
        } catch {
          return createErrorResponse(
            400,
            'MALFORMED_REQUEST',
            'Settle refund request body must be valid JSON.',
            'mock-trace-sales-return-refund-malformed'
          );
        }
        if (!isPlainRecord(parsed)) {
          return createErrorResponse(
            400,
            'MALFORMED_REQUEST',
            'Settle refund request body must be a JSON object.',
            'mock-trace-sales-return-refund-malformed'
          );
        }
        body = parsed;
      }

      const idempotency = parseIdempotencyKey(request, body);
      if (!idempotency.ok) {
        return idempotency.response;
      }

      const id = typeof params.id === 'string' ? params.id : '';
      const recordIndex = dataset.returns.findIndex(
        (item) => item.createDto.return_id === id
      );
      const record =
        recordIndex >= 0 ? dataset.returns[recordIndex] : undefined;
      if (!record) {
        return createErrorResponse(
          404,
          'NOT_FOUND',
          'Sales return was not found.',
          'mock-trace-sales-return-not-found'
        );
      }

      if (!isActorAuthorizedForBranch(auth.actor, record.createDto.branch_id)) {
        return forbiddenBranchResponse(record.createDto.branch_id);
      }

      const replay = checkIdempotencyReplay(idempotency.value);
      if (replay) {
        return replay;
      }

      const details: NormalizedApiErrorDetail[] = [];

      if (
        body.refund_method !== undefined &&
        !isPaymentMethod(body.refund_method)
      ) {
        details.push({
          field: 'refund_method',
          issue: 'Refund method must be CASH.',
        });
      }

      if (body.note !== undefined && body.note !== null) {
        if (typeof body.note !== 'string') {
          details.push({
            field: 'note',
            issue: 'Note must be a string or null.',
          });
        } else if (body.note.length > 500) {
          details.push({
            field: 'note',
            issue: 'Note must be at most 500 characters.',
          });
        }
      }

      if (details.length > 0) {
        return createErrorResponse(
          422,
          'VALIDATION_ERROR',
          'Deferred refund settlement validation failed.',
          'mock-trace-sales-return-refund-validation',
          details
        );
      }

      if (
        record.createDto.status !== 'POSTED' ||
        record.createDto.refund_status !== 'NOT_REFUNDED'
      ) {
        return createErrorResponse(
          409,
          'INVALID_STATE_TRANSITION',
          'Deferred refund settlement is only allowed for POSTED returns with NOT_REFUNDED status.',
          'mock-trace-sales-return-refund-invalid-state'
        );
      }

      const invoiceIndex = dataset.invoices.findIndex(
        (item) => item.invoice_id === record.createDto.invoice_id
      );
      const invoice =
        invoiceIndex >= 0 ? dataset.invoices[invoiceIndex] : undefined;
      if (!invoice) {
        return createErrorResponse(
          404,
          'NOT_FOUND',
          'Parent sales invoice was not found.',
          'mock-trace-sales-return-refund-invoice-not-found'
        );
      }

      if (invoice.status !== 'ISSUED') {
        return createErrorResponse(
          409,
          'INVALID_STATE_TRANSITION',
          'Parent invoice must be ISSUED to settle a refund.',
          'mock-trace-sales-return-refund-invoice-state'
        );
      }

      const rawDeferredAmount = computeAuthoritativeDeferredRefundAmount(
        record,
        invoice
      );
      const maxInvoiceRefundable = roundAwayFromZero(
        Math.max(0, invoice.paid_amount - invoice.refunded_amount),
        2
      );
      const settledAmount = roundAwayFromZero(
        Math.min(rawDeferredAmount, maxInvoiceRefundable),
        2
      );

      if (settledAmount <= 0) {
        return createErrorResponse(
          422,
          'VALIDATION_ERROR',
          'Sales return has no remaining refundable balance.',
          'mock-trace-sales-return-refund-zero-balance',
          [
            {
              field: 'return_id',
              issue: 'Sales return has no remaining refundable balance.',
            },
          ]
        );
      }

      const nowIso = new Date().toISOString();
      const refundId = nextUuid('ffff');
      const processedByName = resolveEmployeeDisplayName(
        auth.actor.employee_id
      );

      const refundDto: SalesRefund = {
        refund_id: refundId,
        sales_return_id: record.createDto.return_id,
        invoice_id: invoice.invoice_id,
        branch_id: record.createDto.branch_id,
        processed_by_employee_id: auth.actor.employee_id,
        amount: settledAmount,
        method: 'CASH',
        idempotency_key: idempotency.value.effectiveKey,
        refunded_at: nowIso,
      };

      const detailRefundEntry: SalesReturnRefundSummary = {
        refund_id: refundId,
        processed_by_employee_id: auth.actor.employee_id,
        processed_by_employee_name: processedByName,
        amount: settledAmount,
        method: 'CASH',
        refunded_at: nowIso,
      };

      const invoiceRefundEntry: SalesInvoiceRefundSummary = {
        refund_id: refundId,
        sales_return_id: record.createDto.return_id,
        processed_by_employee_id: auth.actor.employee_id,
        processed_by_employee_name: processedByName,
        amount: settledAmount,
        method: 'CASH',
        refunded_at: nowIso,
      };

      const updatedCreateDto: SalesReturn = {
        ...record.createDto,
        refund_amount: settledAmount,
        refund_status: 'REFUNDED',
        refund: refundDto,
      };

      const updatedDetailDto: SalesReturnDetail = {
        ...record.detailDto,
        refund_amount: settledAmount,
        refund_status: 'REFUNDED',
        refunds: [...record.detailDto.refunds, detailRefundEntry],
      };

      dataset.returns = dataset.returns.map((item, idx) =>
        idx === recordIndex
          ? { createDto: updatedCreateDto, detailDto: updatedDetailDto }
          : item
      );

      const nextRefundedAmount = roundAwayFromZero(
        invoice.refunded_amount + settledAmount,
        2
      );
      const nextPaymentStatus: SalesPaymentStatus =
        nextRefundedAmount + 1e-6 >= invoice.paid_amount
          ? 'REFUNDED'
          : 'PARTIALLY_REFUNDED';

      const updatedInvoice: SalesInvoice = {
        ...invoice,
        refunded_amount: nextRefundedAmount,
        payment_status: nextPaymentStatus,
        refunds: [...invoice.refunds, invoiceRefundEntry],
      };
      dataset.invoices = dataset.invoices.map((item, idx) =>
        idx === invoiceIndex ? updatedInvoice : item
      );

      storeIdempotencyResponse(idempotency.value, 200, updatedCreateDto);
      return HttpResponse.json(cloneSalesReturn(updatedCreateDto), {
        status: 200,
      });
    }
  ),
];
