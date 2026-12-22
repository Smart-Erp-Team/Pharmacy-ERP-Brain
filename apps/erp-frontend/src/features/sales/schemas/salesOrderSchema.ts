import { z } from 'zod';
import type { BadgeVariant } from '../../../components/ui/Badge';
import { DEFAULT_PAGE_SIZE } from '../../../lib/api/pagination';
import type { CartItem } from '../../../stores/cartStore';
import type {
  Branch,
  CancelSalesOrderRequest,
  CreateSalesOrderRequest,
  ProductUom,
  ReplaceSalesOrderLinesRequest,
  SalesOrder,
  SalesOrderLine,
  SalesOrderLineRequest,
  SalesOrderStatus,
} from '../../../types/api';

export const MIN_ORDER_LINES = 1;
export const MAX_ORDER_LINES = 200;
export const CANCEL_REASON_MAX_LENGTH = 500;
export const SALES_ORDERS_PAGE_SIZE = DEFAULT_PAGE_SIZE;

export type OrderStatusFilter = 'ALL' | SalesOrderStatus;

export const ORDER_STATUS_FILTER_OPTIONS = [
  { value: 'ALL', label: 'All statuses' },
  { value: 'DRAFT', label: 'Draft' },
  { value: 'COMPLETED', label: 'Completed' },
  { value: 'CANCELLED', label: 'Cancelled' },
] as const;

export function parseOrderStatusFilter(value: string): OrderStatusFilter {
  if (value === 'DRAFT' || value === 'COMPLETED' || value === 'CANCELLED') {
    return value;
  }
  return 'ALL';
}

const POSITIVE_DECIMAL_PATTERN = /^(?:\d+(?:\.\d{1,4})?|\.\d{1,4})$/;

export function roundQuantity4(value: number): number {
  if (!Number.isFinite(value) || value === 0) {
    return 0;
  }
  const rounded = Math.round((value + Number.EPSILON) * 1e4) / 1e4;
  return Object.is(rounded, -0) ? 0 : rounded;
}

/**
 * Parses a positive finite numeric string into a native JSON `number`.
 * Rejects empty strings, zero, negative values, `-0`, `NaN`, and `Infinity`.
 */
export function parsePositiveNumber(value: string): number | null {
  const trimmed = value.trim();
  if (!POSITIVE_DECIMAL_PATTERN.test(trimmed)) {
    return null;
  }
  const parsed = Number(trimmed);
  if (!Number.isFinite(parsed) || parsed <= 0) {
    return null;
  }
  return parsed;
}

/**
 * Strictly filters catalog UOMs for POS selling per Stage 2 contract rules:
 * only active, sellable UOMs with a non-null `sale_unit_price`.
 */
export function filterSellableProductUoms(
  uoms: readonly ProductUom[]
): ProductUom[] {
  return uoms.filter(
    (uom) =>
      uom.is_active &&
      uom.is_sellable &&
      uom.sale_unit_price !== null &&
      Number.isFinite(uom.sale_unit_price) &&
      uom.sale_unit_price >= 0
  );
}

/**
 * Formats a currency amount for display without ever substituting unavailable
 * values with `0` (`DESIGN.md §8`).
 */
import { formatUtcTimestamp } from '../../../lib/dateUtils';
import { formatQuantity } from '../../../lib/formatCurrencyAmount';
export { formatCurrencyAmount } from '../../../lib/formatCurrencyAmount';

export function formatQuantityDisplay(
  value: number | null | undefined
): string {
  return formatQuantity(value);
}

export function formatOrderTimestamp(iso: string | null | undefined): string {
  if (!iso) {
    return 'Unavailable';
  }
  const formatted = formatUtcTimestamp(iso);
  return formatted === 'Unavailable' ? iso : formatted;
}

export function getOrderStatusBadgeVariant(
  status: SalesOrderStatus
): BadgeVariant {
  switch (status) {
    case 'COMPLETED':
      return 'success';
    case 'DRAFT':
      return 'warning';
    case 'CANCELLED':
      return 'neutral';
  }
}

export const salesOrderLineFormSchema = z.object({
  product_id: z.string().trim().min(1, 'Product is required'),
  product_uom_id: z.string().trim().min(1, 'Sellable unit is required'),
  entered_qty: z
    .string()
    .trim()
    .min(1, 'Quantity is required')
    .refine(
      (value) => parsePositiveNumber(value) !== null,
      'Quantity must be a valid number greater than 0'
    ),
  product_name: z.string().optional(),
  product_sku: z.string().nullable().optional(),
  uom_code: z.string().nullable().optional(),
  unit_price_preview: z.number().nullable().optional(),
  tax_rate_preview: z.number().optional(),
});

export type SalesOrderLineFormValues = z.infer<typeof salesOrderLineFormSchema>;

export const salesOrderLinesFormSchema = z.object({
  lines: z
    .array(salesOrderLineFormSchema)
    .min(MIN_ORDER_LINES, 'At least 1 order line is required')
    .max(
      MAX_ORDER_LINES,
      `A sales order cannot exceed ${MAX_ORDER_LINES} lines`
    ),
});

export type SalesOrderLinesFormValues = z.infer<
  typeof salesOrderLinesFormSchema
>;

export const CANCEL_ORDER_REASON_OTHER = 'OTHER' as const;
export const CANCEL_ORDER_REASON_OPTIONS = [
  { value: '', label: 'No reason specified (optional)' },
  ...[
    'Customer changed mind',
    'Customer left before checkout',
    'Duplicate draft order',
    'Item out of stock',
    'Price or coverage discrepancy',
    'Wrong product or unit selected',
  ].map((value) => ({ value, label: value })),
  { value: CANCEL_ORDER_REASON_OTHER, label: 'Other (specify below)' },
] as const;

export const cancelSalesOrderFormSchema = z
  .object({
    reason_choice: z
      .string()
      .refine(
        (value) =>
          CANCEL_ORDER_REASON_OPTIONS.some((option) => option.value === value),
        'Select a cancellation reason.'
      ),
    custom_reason: z
      .string()
      .max(
        CANCEL_REASON_MAX_LENGTH,
        'Cancellation reason cannot exceed 500 characters.'
      ),
  })
  .superRefine(({ reason_choice, custom_reason }, ctx) => {
    if (reason_choice === CANCEL_ORDER_REASON_OTHER && !custom_reason.trim()) {
      ctx.addIssue({
        code: 'custom',
        path: ['custom_reason'],
        message: 'Please enter a cancellation reason.',
      });
    }
  });

export type CancelSalesOrderFormValues = z.infer<
  typeof cancelSalesOrderFormSchema
>;

export function toSalesOrderLineRequests(
  values: SalesOrderLinesFormValues
): SalesOrderLineRequest[] {
  return values.lines.map((line) => ({
    product_id: line.product_id.trim(),
    product_uom_id: line.product_uom_id.trim(),
    entered_qty: parsePositiveNumber(line.entered_qty) ?? 0,
  }));
}

export function toCreateSalesOrderPayload(
  branchId: string,
  values: SalesOrderLinesFormValues
): CreateSalesOrderRequest {
  return {
    branch_id: branchId.trim(),
    lines: toSalesOrderLineRequests(values),
  };
}

export function toReplaceSalesOrderLinesPayload(
  values: SalesOrderLinesFormValues
): ReplaceSalesOrderLinesRequest {
  return {
    lines: toSalesOrderLineRequests(values),
  };
}

export function toCancelSalesOrderPayload(
  values: CancelSalesOrderFormValues
): CancelSalesOrderRequest {
  const choice = values.reason_choice;
  if (!choice) return {};
  return {
    reason:
      choice === CANCEL_ORDER_REASON_OTHER
        ? values.custom_reason.trim()
        : choice,
  };
}

export function cartItemsToOrderLineValues(
  items: readonly CartItem[]
): SalesOrderLineFormValues[] {
  return items.map((item) => ({
    product_id: item.productId,
    product_uom_id: item.productUomId,
    entered_qty: String(item.quantity),
    product_name: item.productName,
    product_sku: item.sku,
    uom_code: item.uomName,
    unit_price_preview: item.unitPrice,
    tax_rate_preview: item.taxRate,
  }));
}

export function orderLinesToFormValues(
  lines: readonly SalesOrderLine[]
): SalesOrderLineFormValues[] {
  return lines.map((line) => ({
    product_id: line.product_id,
    product_uom_id: line.product_uom_id,
    entered_qty: String(line.entered_qty),
    product_name: line.product_name ?? line.product_id,
    product_sku: line.product_sku,
    uom_code: line.uom_code,
    unit_price_preview: line.unit_price_snapshot,
  }));
}

export interface PickedCatalogLineInput {
  readonly productId: string;
  readonly productUomId: string;
  readonly productName: string;
  readonly sku: string | null;
  readonly uomCode: string;
  readonly quantity: number;
  readonly unitPrice: number | null;
  readonly taxRate?: number;
}

export function findMatchingOrderLineIndex(
  lines: readonly SalesOrderLineFormValues[],
  productId: string,
  productUomId: string
): number {
  return lines.findIndex(
    (line) =>
      line.product_id === productId && line.product_uom_id === productUomId
  );
}

export function toOrderLineFormValue(
  picked: PickedCatalogLineInput,
  existingLine?: SalesOrderLineFormValues | null
): SalesOrderLineFormValues {
  const existingQty = existingLine
    ? (parsePositiveNumber(existingLine.entered_qty) ?? 0)
    : 0;
  return {
    product_id: picked.productId,
    product_uom_id: picked.productUomId,
    entered_qty: String(roundQuantity4(existingQty + picked.quantity)),
    product_name: picked.productName,
    product_sku: picked.sku,
    uom_code: picked.uomCode,
    unit_price_preview: picked.unitPrice,
    tax_rate_preview: picked.taxRate,
  };
}

export function toCartItemSnapshot(picked: PickedCatalogLineInput): CartItem {
  return {
    productId: picked.productId,
    productUomId: picked.productUomId,
    productName: picked.productName,
    uomName: picked.uomCode,
    sku: picked.sku ?? '',
    quantity: picked.quantity,
    unitPrice: picked.unitPrice,
    ...(typeof picked.taxRate === 'number' ? { taxRate: picked.taxRate } : {}),
  };
}

export function buildBranchLookup(branches: readonly Branch[]) {
  const active = branches.filter((branch) => branch.is_active);
  const nameById = new Map<string, string>();
  const filterOptions: Array<{ value: string; label: string }> = [
    { value: '', label: 'All branches' },
  ];
  for (const branch of active) {
    const label = `${branch.name} (${branch.branch_code})`;
    nameById.set(branch.branch_id, label);
    filterOptions.push({ value: branch.branch_id, label });
  }
  return { active, nameById, filterOptions };
}

export interface RepricingLineDelta {
  readonly key: string;
  readonly productName: string;
  readonly uomCode: string;
  readonly previousUnitPrice: number | null;
  readonly previousTaxRate: number | null;
  readonly updatedTaxRate: number;
  readonly updatedUnitPrice: number;
  readonly previousLineTotal: number | null;
  readonly updatedLineTotal: number;
}

export interface RepricingSummary {
  readonly hasChanges: boolean;
  readonly currencyCode: string;
  readonly previousGrandTotal: number;
  readonly updatedGrandTotal: number;
  readonly grandTotalDelta: number;
  readonly lineDeltas: readonly RepricingLineDelta[];
}

function lineCompositeKey(productId: string, productUomId: string): string {
  return `${productId}:${productUomId}`;
}

function roundMoneyDelta(value: number): number {
  const rounded = Math.round((value + Number.EPSILON) * 100) / 100;
  return Object.is(rounded, -0) ? 0 : rounded;
}

/**
 * Compares server-returned pricing on an updated draft order against the prior
 * order snapshot (and optional catalog preview prices for newly added lines)
 * so the cashier sees any repricing delta before checkout.
 */
export function computeRepricingDiffs(
  previousOrder: SalesOrder,
  updatedOrder: SalesOrder,
  submittedLines: readonly SalesOrderLineFormValues[] = []
): RepricingSummary {
  const prevByKey = new Map<string, SalesOrderLine>();
  for (const line of previousOrder.lines) {
    prevByKey.set(lineCompositeKey(line.product_id, line.product_uom_id), line);
  }

  const previews = new Map(
    submittedLines.map((line) => [
      lineCompositeKey(line.product_id, line.product_uom_id),
      line,
    ])
  );
  const lineDeltas: RepricingLineDelta[] = [];

  for (const nextLine of updatedOrder.lines) {
    const key = lineCompositeKey(nextLine.product_id, nextLine.product_uom_id);
    const prevLine = prevByKey.get(key);
    const preview = previews.get(key);
    const baselineUnitPrice =
      prevLine?.unit_price_snapshot ?? preview?.unit_price_preview ?? null;
    const baselineTaxRate =
      prevLine?.tax_rate_snapshot ?? preview?.tax_rate_preview ?? null;
    const priceChanged =
      baselineUnitPrice !== null &&
      nextLine.unit_price_snapshot !== baselineUnitPrice;
    const taxChanged =
      baselineTaxRate !== null &&
      nextLine.tax_rate_snapshot !== baselineTaxRate;
    if (priceChanged || taxChanged) {
      lineDeltas.push({
        key,
        productName: nextLine.product_name ?? nextLine.product_id,
        uomCode: nextLine.uom_code ?? nextLine.product_uom_id,
        previousUnitPrice: priceChanged ? baselineUnitPrice : null,
        previousTaxRate: taxChanged ? baselineTaxRate : null,
        updatedTaxRate: nextLine.tax_rate_snapshot,
        updatedUnitPrice: nextLine.unit_price_snapshot,
        previousLineTotal: prevLine ? prevLine.line_total : null,
        updatedLineTotal: nextLine.line_total,
      });
    }
  }

  const grandTotalDelta = roundMoneyDelta(
    updatedOrder.estimated_grand_total - previousOrder.estimated_grand_total
  );

  return {
    hasChanges: lineDeltas.length > 0,
    currencyCode: updatedOrder.currency_code,
    previousGrandTotal: previousOrder.estimated_grand_total,
    updatedGrandTotal: updatedOrder.estimated_grand_total,
    grandTotalDelta,
    lineDeltas,
  };
}
