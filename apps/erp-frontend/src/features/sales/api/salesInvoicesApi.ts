/**
 * Pharmacy ERP — Stage 2 Sales Invoices API Client
 *
 * Read-only transport & contract-normalization layer for `/sales-invoices`:
 *  - `listSalesInvoices`: `GET /sales-invoices` -> `PagedResult<NormalizedSalesInvoiceSummary>`
 *  - `getSalesInvoiceById`: `GET /sales-invoices/{id}` -> `NormalizedSalesInvoice`
 *
 * Strictly separate from `CompleteSalesOrderResult` (`POST /sales-orders/{id}/complete`).
 * Contains zero React code.
 */

import { salesDateRange } from '../../../lib/api/salesDateRange';
import { apiClient, toInvalidResponseError } from '../../../lib/api/client';
import { ContractValidationError } from '../../../lib/api/normalizers';
import {
  buildPaginationQueryParams,
  parsePagedResult,
} from '../../../lib/api/pagination';
import {
  normalizeSalesInvoice,
  normalizeSalesInvoicesSummary,
  normalizeSalesInvoiceSummary,
} from '../../../lib/api/salesNormalizers';
import type {
  ListSalesInvoicesParams,
  NormalizedSalesInvoice,
  NormalizedSalesInvoicesSummary,
  NormalizedSalesInvoiceSummary,
  PagedResult,
  SalesInvoicesSummaryQueryParams,
} from '../../../types/api';

export type { ListSalesInvoicesParams, SalesInvoicesSummaryQueryParams };

function normalizeContractResponse<T>(
  normalizer: (raw: unknown, endpoint?: string) => T,
  data: unknown,
  endpoint: string,
  status?: number
): T {
  try {
    return normalizer(data, endpoint);
  } catch (error: unknown) {
    if (error instanceof ContractValidationError) {
      throw toInvalidResponseError(error, status);
    }
    throw error;
  }
}

export async function listSalesInvoices(
  params: ListSalesInvoicesParams = {}
): Promise<PagedResult<NormalizedSalesInvoiceSummary>> {
  const endpoint = '/sales-invoices';
  const branchId = params.branch_id?.trim();
  const invoiceNo = params.invoice_no?.trim();

  const queryParams: ListSalesInvoicesParams = {
    ...buildPaginationQueryParams({
      page: params.page,
      page_size: params.page_size,
    }),
    ...(branchId ? { branch_id: branchId } : {}),
    ...(invoiceNo ? { invoice_no: invoiceNo } : {}),
    ...(params.payment_status !== undefined
      ? { payment_status: params.payment_status }
      : {}),
    ...salesDateRange(params.from_date, params.to_date),
  };

  const { data } = await apiClient.get<unknown>(endpoint, {
    params: queryParams,
  });

  return parsePagedResult<NormalizedSalesInvoiceSummary>(
    data,
    endpoint,
    (item, index) =>
      normalizeSalesInvoiceSummary(item, `${endpoint}.items[${index}]`)
  );
}

export async function getSalesInvoicesSummary(
  params: SalesInvoicesSummaryQueryParams = {}
): Promise<NormalizedSalesInvoicesSummary> {
  const endpoint = '/sales-invoices/summary';
  const branchId = params.branch_id?.trim();
  const invoiceNo = params.invoice_no?.trim();

  const queryParams: SalesInvoicesSummaryQueryParams = {
    ...(branchId ? { branch_id: branchId } : {}),
    ...(invoiceNo ? { invoice_no: invoiceNo } : {}),
    ...(params.payment_status !== undefined
      ? { payment_status: params.payment_status }
      : {}),
    ...salesDateRange(params.from_date, params.to_date),
  };

  const { data, status } = await apiClient.get<unknown>(endpoint, {
    params: queryParams,
  });

  return normalizeContractResponse(
    normalizeSalesInvoicesSummary,
    data,
    endpoint,
    status
  );
}

export async function getSalesInvoiceById(
  invoiceId: string
): Promise<NormalizedSalesInvoice> {
  const normalizedInvoiceId = invoiceId.trim();
  if (!normalizedInvoiceId) {
    throw new Error('Invoice ID is required.');
  }

  const endpoint = `/sales-invoices/${encodeURIComponent(normalizedInvoiceId)}`;
  const { data, status } = await apiClient.get<unknown>(endpoint);

  return normalizeContractResponse(
    normalizeSalesInvoice,
    data,
    endpoint,
    status
  );
}
