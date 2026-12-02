/**
 * Pharmacy ERP — Stage 2 POS Sales Orders API Client
 *
 * Covers all 6 Sales Orders endpoints (`contracts/openapi.erp.yaml` & `FRONTEND.md §8`):
 *  - GET  /api/v1/sales-orders
 *  - GET  /api/v1/sales-orders/:id
 *  - POST /api/v1/sales-orders
 *  - PUT  /api/v1/sales-orders/:id/lines
 *  - POST /api/v1/sales-orders/:id/complete
 *  - POST /api/v1/sales-orders/:id/cancel
 *
 * Pure async transport layer: no React, no state, no toasts, no navigation.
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
  normalizeCompleteSalesOrderResult,
  normalizeSalesOrder,
  normalizeSalesOrderSummary,
} from '../../../lib/api/salesNormalizers';
import type {
  CancelSalesOrderRequest,
  CompleteSalesOrderRequest,
  CreateSalesOrderRequest,
  ListSalesOrdersParams,
  NormalizedCompleteSalesOrderResult,
  NormalizedSalesOrder,
  NormalizedSalesOrderSummary,
  PagedResult,
  ReplaceSalesOrderLinesRequest,
} from '../../../types/api';

export type { ListSalesOrdersParams, MutationRequestOptions };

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

function requireOrderId(orderId: string): string {
  const normalized = orderId.trim();
  if (!normalized) {
    throw new Error('orderId is required.');
  }
  return normalized;
}

export async function listSalesOrders(
  params: ListSalesOrdersParams = {}
): Promise<PagedResult<NormalizedSalesOrderSummary>> {
  const endpoint = '/sales-orders';
  const branchId = params.branch_id?.trim();
  const fromDate = params.from_date?.trim();
  const toDate = params.to_date?.trim();

  const queryParams: ListSalesOrdersParams = {
    ...buildPaginationQueryParams({
      page: params.page,
      page_size: params.page_size,
    }),
    ...(branchId ? { branch_id: branchId } : {}),
    ...(params.status !== undefined ? { status: params.status } : {}),
    ...(fromDate ? { from_date: fromDate } : {}),
    ...(toDate ? { to_date: toDate } : {}),
  };

  const { data } = await apiClient.get<unknown>(endpoint, {
    params: queryParams,
  });

  return parsePagedResult<NormalizedSalesOrderSummary>(data, endpoint, (item) =>
    normalizeSalesOrderSummary(item, endpoint)
  );
}

export async function getSalesOrderById(
  orderId: string
): Promise<NormalizedSalesOrder> {
  const normalizedOrderId = requireOrderId(orderId);
  const endpoint = `/sales-orders/${encodeURIComponent(normalizedOrderId)}`;
  const { data, status } = await apiClient.get<unknown>(endpoint);

  return normalizeContractResponse(normalizeSalesOrder, data, endpoint, status);
}

export async function createSalesOrder(
  payload: CreateSalesOrderRequest,
  options?: MutationRequestOptions
): Promise<NormalizedSalesOrder> {
  const endpoint = '/sales-orders';
  const { data, status } = await apiClient.post<unknown>(
    endpoint,
    payload,
    buildMutationConfig(options)
  );

  return normalizeContractResponse(normalizeSalesOrder, data, endpoint, status);
}

export async function replaceSalesOrderLines(
  orderId: string,
  payload: ReplaceSalesOrderLinesRequest,
  options?: MutationRequestOptions
): Promise<NormalizedSalesOrder> {
  const normalizedOrderId = requireOrderId(orderId);
  const endpoint = `/sales-orders/${encodeURIComponent(normalizedOrderId)}/lines`;
  const { data, status } = await apiClient.put<unknown>(
    endpoint,
    payload,
    buildMutationConfig(options)
  );

  return normalizeContractResponse(normalizeSalesOrder, data, endpoint, status);
}

export async function completeSalesOrder(
  orderId: string,
  payload: CompleteSalesOrderRequest,
  options?: MutationRequestOptions
): Promise<NormalizedCompleteSalesOrderResult> {
  const normalizedOrderId = requireOrderId(orderId);
  const endpoint = `/sales-orders/${encodeURIComponent(normalizedOrderId)}/complete`;
  const { data, status } = await apiClient.post<unknown>(
    endpoint,
    payload,
    buildMutationConfig(options)
  );

  return normalizeContractResponse(
    normalizeCompleteSalesOrderResult,
    data,
    endpoint,
    status
  );
}

export async function cancelSalesOrder(
  orderId: string,
  payload?: CancelSalesOrderRequest,
  options?: MutationRequestOptions
): Promise<NormalizedSalesOrder> {
  const normalizedOrderId = requireOrderId(orderId);
  const endpoint = `/sales-orders/${encodeURIComponent(normalizedOrderId)}/cancel`;
  const { data, status } = await apiClient.post<unknown>(
    endpoint,
    payload ?? {},
    buildMutationConfig(options)
  );

  return normalizeContractResponse(normalizeSalesOrder, data, endpoint, status);
}
