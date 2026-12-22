/**
 * Pharmacy ERP — Shared Read-Only Inventory Summary Lookup Helper
 *
 * Shared by `features/inventory`, `features/sales`, and `features/products`
 * so branch stock availability can be read through a single cached query key
 * without cross-feature imports (`STRUCTURE.md §§1, 2, 5`).
 */

import { useQuery, type UseQueryResult } from '@tanstack/react-query';
import type { InventorySummary, StockBalance } from '../../types/api';
import { INVENTORY_SUMMARY_KEY } from '../inventoryCache';
import { normalizeInventorySummary } from './catalogInventoryNormalizers';
import {
  apiClient,
  normalizeContractResponse,
  toInvalidResponseError,
} from './client';
import { ContractValidationError } from './normalizers';

export interface GetInventorySummaryParams {
  branch_id: string;
  product_id: string;
}

export interface InventorySummaryQueryParams {
  branch_id?: string | null;
  product_id?: string | null;
}

export interface UseInventorySummaryLookupOptions {
  enabled?: boolean;
}

export function inventorySummaryQueryKey(params: GetInventorySummaryParams) {
  return [...INVENTORY_SUMMARY_KEY, params] as const;
}

export async function getInventorySummary(
  params: GetInventorySummaryParams
): Promise<InventorySummary> {
  const endpoint = '/inventory/summary';
  const branchId = params.branch_id.trim();
  const productId = params.product_id.trim();
  if (!branchId) throw new Error('branch_id is required.');
  if (!productId) throw new Error('product_id is required.');

  const queryParams: GetInventorySummaryParams = {
    branch_id: branchId,
    product_id: productId,
  };

  const { data, status } = await apiClient.get<unknown>(endpoint, {
    params: queryParams,
  });

  const summary = normalizeContractResponse(
    normalizeInventorySummary,
    data,
    endpoint,
    status
  );
  const matches = (row: Pick<StockBalance, 'branch_id' | 'product_id'>) =>
    row.branch_id === queryParams.branch_id &&
    row.product_id === queryParams.product_id;

  if (
    !matches(summary) ||
    summary.locations_and_lots.some(
      (row) => !matches(row) || row.organization_id !== summary.organization_id
    )
  ) {
    throw toInvalidResponseError(
      new ContractValidationError(
        'Inventory summary does not match the requested branch and product.',
        endpoint
      ),
      status
    );
  }

  return summary;
}

export function useInventorySummaryLookup(
  params: InventorySummaryQueryParams,
  options: UseInventorySummaryLookupOptions = {}
): UseQueryResult<InventorySummary, Error> {
  const normalizedBranchId = params.branch_id?.trim() ?? '';
  const normalizedProductId = params.product_id?.trim() ?? '';
  const queryParams: GetInventorySummaryParams = {
    branch_id: normalizedBranchId,
    product_id: normalizedProductId,
  };

  return useQuery({
    queryKey: inventorySummaryQueryKey(queryParams),
    queryFn: () => {
      if (!normalizedBranchId || !normalizedProductId) {
        return Promise.reject(
          new Error('Branch ID and Product ID are required.')
        );
      }
      return getInventorySummary(queryParams);
    },
    enabled:
      Boolean(normalizedBranchId) &&
      Boolean(normalizedProductId) &&
      (options.enabled ?? true),
  });
}
