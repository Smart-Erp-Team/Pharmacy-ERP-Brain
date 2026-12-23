import type { CartItem, CartPreviewTotals } from '../../../stores/cartStore';
import type { NormalizedSalesOrder, SalesOrder } from '../../../types/api';

/**
 * Builds a display-only `SalesOrder` shape from local cart items so
 * `CheckoutFormBody` can be reused before `POST /sales-orders` runs.
 */
export function buildPreviewSalesOrder(
  branchId: string,
  currencyCode: string,
  items: readonly CartItem[],
  totals: CartPreviewTotals
): SalesOrder {
  const now = new Date().toISOString();
  return {
    sales_order_id: '',
    organization_id: '',
    branch_id: branchId,
    created_by_employee_id: '',
    created_by_employee_name: null,
    order_no: 'New Sale',
    channel: 'POS',
    order_status: 'DRAFT',
    currency_code: currencyCode,
    estimated_subtotal: totals.subtotal ?? 0,
    estimated_discount_total: 0,
    estimated_tax_total: totals.taxTotal ?? 0,
    estimated_grand_total: totals.grandTotal ?? 0,
    idempotency_key: '',
    created_at: now,
    completed_at: null,
    lines: items.map((item, idx) => {
      const unitPrice = item.unitPrice ?? 0;
      const lineSubtotal =
        Math.round((item.quantity * unitPrice + Number.EPSILON) * 100) / 100;
      const taxRate = item.taxRate ?? 0;
      const taxAmount =
        Math.round((lineSubtotal * taxRate + Number.EPSILON) * 100) / 100;
      return {
        order_line_id: `${item.productId}:${item.productUomId}:${idx}`,
        product_id: item.productId,
        product_uom_id: item.productUomId,
        product_name: item.productName,
        product_sku: item.sku || null,
        uom_code: item.uomName || null,
        entered_qty: item.quantity,
        conversion_snapshot: 1,
        quantity_base: item.quantity,
        unit_price_snapshot: unitPrice,
        discount_amount: 0,
        tax_rate_snapshot: taxRate,
        tax_amount_snapshot: taxAmount,
        line_total:
          Math.round((lineSubtotal + taxAmount + Number.EPSILON) * 100) / 100,
      };
    }),
  };
}

export function hasGrandTotalMismatch(
  serverOrder: NormalizedSalesOrder,
  previewTotal: number | null,
  tenderedCash: number
): boolean {
  const serverCents = Math.round(serverOrder.estimated_grand_total * 100);
  const tenderedCents = Math.round(tenderedCash * 100);
  if (tenderedCents < serverCents) {
    return true;
  }
  if (previewTotal === null) {
    return false;
  }
  return Math.abs(serverCents - Math.round(previewTotal * 100)) > 0;
}
