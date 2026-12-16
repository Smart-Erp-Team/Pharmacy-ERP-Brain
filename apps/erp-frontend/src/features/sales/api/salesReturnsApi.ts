/**
 * Pharmacy ERP — Stage 2 Sales Returns & Refunds API Layer
 *
 * Pure typed async transport functions for the 5 Sales Returns endpoints:
 *  - GET  /api/v1/sales-returns                    (`PagedResult<NormalizedSalesReturnSummary>`)
 *  - GET  /api/v1/sales-returns/{id}               (`NormalizedSalesReturnDetail`)
 *  - GET  /api/v1/sales-returns/eligible-approvers (`NormalizedEligibleReturnApprover[]`)
 *  - POST /api/v1/sales-returns                    (`NormalizedSalesReturn`)
 *  - POST /api/v1/sales-returns/{id}/refund        (`NormalizedSalesReturn`)
 *
 * Architectural invariants (`api-server-state` & `contracts-types`):
 *  - Uses the single shared `apiClient` instance; contains zero React code.
 *  - Keeps POST create/settle (`NormalizedSalesReturn`) strictly separate from GET detail
 *    (`NormalizedSalesReturnDetail` with `stock_movements[]` and `refunds[]`).
 *  - Converts every `ContractValidationError` into `ApiClientError('INVALID_RESPONSE')`.
 */

import { salesDateRange } from '../../../lib/api/salesDateRange';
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
  normalizeEligibleReturnApprover,
  normalizeSalesReturn,
  normalizeSalesReturnDetail,
  normalizeSalesReturnSummary,
} from '../../../lib/api/salesNormalizers';
import type {
  CreateSalesReturnRequest,
  ListSalesReturnsParams,
  NormalizedEligibleReturnApprover,
  NormalizedSalesReturn,
  NormalizedSalesReturnDetail,
  NormalizedSalesReturnSummary,
  PagedResult,
  SettleSalesReturnRefundRequest,
  Uuid,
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

  const queryParams: ListSalesReturnsParams = {
    ...buildPaginationQueryParams({
      page: params.page,
      page_size: params.page_size,
    }),
    ...(branchId ? { branch_id: branchId } : {}),
    ...(invoiceId ? { invoice_id: invoiceId } : {}),
    ...salesDateRange(params.from_date, params.to_date),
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
 * Lists non-PII active Admin and Pharmacist employees authorized to approve
 * sales returns at a target branch (`GET /api/v1/sales-returns/eligible-approvers`),
 * excluding the caller's own employee ID for separation of duties.
 */
export async function listEligibleReturnApprovers(
  branchId: Uuid
): Promise<NormalizedEligibleReturnApprover[]> {
  const normalizedBranchId = branchId.trim();
  if (!normalizedBranchId) {
    throw new Error('branchId is required.');
  }

  const endpoint = '/sales-returns/eligible-approvers';
  const { data, status } = await apiClient.get<unknown>(endpoint, {
    params: { branch_id: normalizedBranchId },
  });

  if (!Array.isArray(data)) {
    throw toInvalidResponseError(
      new ContractValidationError(
        `${endpoint}: Expected an array of EligibleReturnApproverDto.`,
        endpoint
      ),
      status
    );
  }

  try {
    return data.map((item, index) =>
      normalizeEligibleReturnApprover(item, `${endpoint}[${index}]`)
    );
  } catch (error: unknown) {
    if (error instanceof ContractValidationError) {
      throw toInvalidResponseError(error, status);
    }
    throw error;
  }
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

/**
 * Settles a deferred cash refund for an existing `POSTED` `NOT_REFUNDED` sales
 * return (`POST /api/v1/sales-returns/{id}/refund`, `BranchLocal` runtime only).
 */
export async function settleSalesReturnRefund(
  returnId: Uuid,
  payload: SettleSalesReturnRefundRequest = {},
  options?: MutationRequestOptions
): Promise<NormalizedSalesReturn> {
  const normalizedReturnId = returnId.trim();
  if (!normalizedReturnId) {
    throw new Error('returnId is required.');
  }

  const endpoint = `/sales-returns/${encodeURIComponent(normalizedReturnId)}/refund`;
  const requestBody: SettleSalesReturnRefundRequest = {
    ...payload,
    refund_method: payload.refund_method ?? 'CASH',
  };
  const { data, status } = await apiClient.post<unknown>(
    endpoint,
    requestBody,
    buildMutationConfig(options)
  );

  if (status !== 200)
    throw toInvalidResponseError(
      new ContractValidationError(
        'Expected HTTP 200 for a settled refund.',
        endpoint
      ),
      status
    );
  const result = normalizeContractResponse(
    normalizeSalesReturn,
    data,
    endpoint,
    status
  );
  const receipt = result.refund;
  const expectedKey =
    options?.idempotencyKey?.trim() || payload.idempotency_key?.trim();
  if (
    result.return_id !== normalizedReturnId ||
    result.status !== 'POSTED' ||
    result.refund_status !== 'REFUNDED' ||
    !receipt ||
    receipt.sales_return_id !== result.return_id ||
    receipt.branch_id !== result.branch_id ||
    receipt.invoice_id !== result.invoice_id ||
    receipt.method !== requestBody.refund_method ||
    receipt.amount <= 0 ||
    receipt.amount !== result.refund_amount ||
    (expectedKey && receipt.idempotency_key !== expectedKey)
  ) {
    throw toInvalidResponseError(
      new ContractValidationError(
        'Cash refund receipt does not match this settlement.',
        endpoint
      ),
      status
    );
  }
  return result;
}
