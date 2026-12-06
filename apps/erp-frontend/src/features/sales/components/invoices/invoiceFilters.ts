import {
  DEFAULT_PAGE_SIZE,
  buildPaginationQueryParams,
} from '../../../../lib/api/pagination';
import type {
  ListSalesInvoicesParams,
  PaymentStatus,
} from '../../../../types/api';

export interface InvoiceFilterState {
  invoiceNo: string;
  branchId: string;
  paymentStatus: PaymentStatus | '';
  fromDate: string;
  toDate: string;
}

export const EMPTY_INVOICE_FILTERS: InvoiceFilterState = {
  invoiceNo: '',
  branchId: '',
  paymentStatus: '',
  fromDate: '',
  toDate: '',
};

export function hasActiveInvoiceFilters(
  filters: InvoiceFilterState,
  showBranchFilter: boolean
): boolean {
  return Boolean(
    filters.invoiceNo.trim() ||
    (showBranchFilter && filters.branchId) ||
    filters.paymentStatus ||
    filters.fromDate ||
    filters.toDate
  );
}

export function buildInvoicesQueryParams(
  page: number,
  filters: InvoiceFilterState,
  effectiveBranchId: string | undefined
): ListSalesInvoicesParams {
  return {
    ...buildPaginationQueryParams({ page, page_size: DEFAULT_PAGE_SIZE }),
    ...(effectiveBranchId ? { branch_id: effectiveBranchId } : {}),
    ...(filters.invoiceNo.trim()
      ? { invoice_no: filters.invoiceNo.trim() }
      : {}),
    ...(filters.paymentStatus ? { payment_status: filters.paymentStatus } : {}),
    ...(filters.fromDate ? { from_date: filters.fromDate } : {}),
    ...(filters.toDate ? { to_date: filters.toDate } : {}),
  };
}
