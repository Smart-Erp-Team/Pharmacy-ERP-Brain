import type { NormalizedSalesInvoiceSummary } from '../../../../types/api';

export const INVOICE_BASE_COLUMNS = [
  { label: 'Invoice No', numeric: false, skeleton: 'h-4 w-32' },
  { label: 'Issued At', numeric: false, skeleton: 'h-4 w-32' },
  { label: 'Branch', numeric: false, skeleton: 'h-4 w-36' },
  { label: 'Status', numeric: false, skeleton: 'h-5 w-32' },
  { label: 'Grand Total', numeric: true, skeleton: 'ml-auto h-4 w-20' },
  { label: 'Paid', numeric: true, skeleton: 'ml-auto h-4 w-20' },
  { label: 'Refunded', numeric: true, skeleton: 'ml-auto h-4 w-20' },
] as const;

export const INVOICE_COLUMNS_WITH_ACTIONS = [
  ...INVOICE_BASE_COLUMNS,
  { label: 'Actions', numeric: false, skeleton: 'ml-auto h-7 w-20' },
] as const;

export function resolveInvoiceReturnDisabledReason(
  invoice: NormalizedSalesInvoiceSummary,
  getReturnDisabledReason?: (
    invoice: NormalizedSalesInvoiceSummary
  ) => string | null,
  canReturnInvoice?: (invoice: NormalizedSalesInvoiceSummary) => boolean
): string | null {
  if (getReturnDisabledReason) return getReturnDisabledReason(invoice);
  if (canReturnInvoice && !canReturnInvoice(invoice)) {
    return invoice.payment_status === 'REFUNDED'
      ? 'Already fully refunded'
      : 'Returns unavailable';
  }
  return null;
}
