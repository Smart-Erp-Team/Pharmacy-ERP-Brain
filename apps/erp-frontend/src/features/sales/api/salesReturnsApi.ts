/**
 * Pharmacy ERP — Stage 2 Sales Returns & Refunds API Layer
 *
 * Pure typed async transport functions for the 3 Sales Returns endpoints:
 *  - GET  /api/v1/sales-returns       (`PagedResult<NormalizedSalesReturnSummary>`)
 *  - GET  /api/v1/sales-returns/{id}  (`NormalizedSalesReturnDetail`)
 *  - POST /api/v1/sales-returns       (`NormalizedSalesReturn`)
 *
 * Architectural invariants (`api-server-state` & `contracts-types`):
 *  - Uses the single shared `apiClient` instance; contains zero React code.
 *  - Keeps POST create (`NormalizedSalesReturn`) strictly separate from GET detail
 *    (`NormalizedSalesReturnDetail` with `stock_movements[]` and `refunds[]`).
 *  - Converts every `ContractValidationError` into `ApiClientError('INVALID_RESPONSE')`.
 */

import { apiClient, toInvalidResponseError } from '../../../lib/api/client';
import {
  buildMutationConfig,
  type MutationRequestOptions,
} from '../../../lib/api/idempotency';
import { ContractValidationError } from '../../../lib/api/normalizers';
import {
  buildPaginationQueryParams,
  parsePagedResult,
} from '../../../lib/api/pagination';
import {
  normalizeSalesReturn,
  normalizeSalesReturnDetail,
  normalizeSalesReturnSummary,
} from '../../../lib/api/salesNormalizers';
import type {
  CreateSalesReturnRequest,
  ListSalesReturnsParams,
  NormalizedSalesReturn,
  NormalizedSalesReturnDetail,
  NormalizedSalesReturnSummary,
  PagedResult,
} from '../../../types/api';

export type { ListSalesReturnsParams, MutationRequestOptions };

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

/**
 * Lists paginated sales returns (`GET /api/v1/sales-returns`) within authorized
 * branches, forwarding optional `branch_id`, `invoice_id`, `from_date`, `to_date`,
 * `page`, and `page_size` filters.
 */
export async function listSalesReturns(
  params: ListSalesReturnsParams = {}
): Promise<PagedResult<NormalizedSalesReturnSummary>> {
  const endpoint = '/sales-returns';
  const branchId = params.branch_id?.trim();
  const invoiceId = params.invoice_id?.trim();
  const fromDate = params.from_date?.trim();
  const toDate = params.to_date?.trim();

  const queryParams: ListSalesReturnsParams = {
    ...buildPaginationQueryParams({
      page: params.page,
      page_size: params.page_size,
    }),
    ...(branchId ? { branch_id: branchId } : {}),
    ...(invoiceId ? { invoice_id: invoiceId } : {}),
    ...(fromDate ? { from_date: fromDate } : {}),
    ...(toDate ? { to_date: toDate } : {}),
  };

  const { data } = await apiClient.get<unknown>(endpoint, {
    params: queryParams,
  });

  return parsePagedResult<NormalizedSalesReturnSummary>(
    data,
    endpoint,
    (item) => normalizeSalesReturnSummary(item, endpoint)
  );
}

/**
 * Retrieves an enriched sales return detail by ID (`GET /api/v1/sales-returns/{id}`),
 * including `lines[]`, linked `stock_movements[]` (`SALES_RETURN_IN` / `SCRAP_OUT`),
 * and `refunds[]`.
 */
export async function getSalesReturnById(
  returnId: string
): Promise<NormalizedSalesReturnDetail> {
  const normalizedReturnId = returnId.trim();
  if (!normalizedReturnId) {
    throw new Error('returnId is required.');
  }

  const endpoint = `/sales-returns/${encodeURIComponent(normalizedReturnId)}`;
  const { data, status } = await apiClient.get<unknown>(endpoint);

  return normalizeContractResponse(
    normalizeSalesReturnDetail,
    data,
    endpoint,
    status
  );
}

/**
 * Atomically posts a sales return and optional cash refund (`POST /api/v1/sales-returns`,
 * `BranchLocal` runtime only). Returns `NormalizedSalesReturn` (distinct from
 * `NormalizedSalesReturnDetail`).
 */
export async function createSalesReturn(
  payload: CreateSalesReturnRequest,
  options?: MutationRequestOptions
): Promise<NormalizedSalesReturn> {
  const endpoint = '/sales-returns';
  const { data, status } = await apiClient.post<unknown>(
    endpoint,
    payload,
    buildMutationConfig(options)
  );

  return normalizeContractResponse(
    normalizeSalesReturn,
    data,
    endpoint,
    status
  );
}
