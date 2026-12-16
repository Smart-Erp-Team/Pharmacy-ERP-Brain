import { useMemo } from 'react';
import { isManuallyReversibleTxnType } from '../../../lib/api/catalogInventoryNormalizers';
import type { InventoryTxn } from '../../../types/api';
import { useQuery } from '@tanstack/react-query';
import {
  fetchAllPages,
  keepPreviousDataForSameBranch,
} from '../../../lib/api/pagination';
import {
  getInventorySummary,
  isInventoryStockStatusFilter,
  listInventoryBalances,
  listInventoryBatches,
  listInventoryLocations,
  listInventoryTransactions,
  type GetInventorySummaryParams,
  type ListInventoryBalancesParams,
  type ListInventoryBatchesParams,
  type ListInventoryLocationsParams,
  type ListInventoryTransactionsParams,
} from '../api/inventoryApi';
import {
  inventoryKeys,
  type AllInventoryBalancesKeyParams,
  type AllInventoryBatchesKeyParams,
  type AllInventoryLocationsKeyParams,
  type AllInventoryTransactionsKeyParams,
} from './inventoryKeys';

export interface UseInventoryQueryOptions {
  enabled?: boolean;
}

export type InventoryLocationsQueryParams = ListInventoryLocationsParams;

export type InventoryBatchesQueryParams = ListInventoryBatchesParams;

export type InventoryBalancesQueryParams = ListInventoryBalancesParams;

export interface InventorySummaryQueryParams {
  branch_id?: string | null;
  product_id?: string | null;
}

export type InventoryTransactionsQueryParams = ListInventoryTransactionsParams;

export type AllInventoryLocationsQueryParams = AllInventoryLocationsKeyParams;

export type AllInventoryBatchesQueryParams = AllInventoryBatchesKeyParams;

export type AllInventoryBalancesQueryParams = AllInventoryBalancesKeyParams;

export type AllInventoryTransactionsQueryParams =
  AllInventoryTransactionsKeyParams;

export function useInventoryLocationsQuery(
  params: InventoryLocationsQueryParams,
  options: UseInventoryQueryOptions = {}
) {
  const normalizedBranchId = params.branch_id.trim();
  const queryParams: ListInventoryLocationsParams = {
    ...params,
    branch_id: normalizedBranchId,
  };

  return useQuery({
    queryKey: inventoryKeys.locationList(queryParams),
    queryFn: () => listInventoryLocations(queryParams),
    placeholderData: keepPreviousDataForSameBranch(normalizedBranchId),
    enabled: Boolean(normalizedBranchId) && (options.enabled ?? true),
  });
}

function normalizeBatchesKeyParams(
  params: AllInventoryBatchesKeyParams = {}
): AllInventoryBatchesKeyParams {
  const productId = params.product_id?.trim();
  const expiringBefore = params.expiring_before?.trim();
  const search = params.search?.trim();

  return {
    ...(productId ? { product_id: productId } : {}),
    ...(params.status !== undefined ? { status: params.status } : {}),
    ...(expiringBefore ? { expiring_before: expiringBefore } : {}),
    ...(search ? { search } : {}),
  };
}

function normalizeBatchesParams(
  params: ListInventoryBatchesParams = {}
): ListInventoryBatchesParams {
  return {
    ...normalizeBatchesKeyParams(params),
    ...(params.page !== undefined ? { page: params.page } : {}),
    ...(params.page_size !== undefined ? { page_size: params.page_size } : {}),
  };
}

function normalizeBalancesKeyParams(
  params: AllInventoryBalancesKeyParams
): AllInventoryBalancesKeyParams {
  const normalizedBranchId = params.branch_id.trim();
  const productId = params.product_id?.trim();
  const locationId = params.location_id?.trim();
  const batchId = params.batch_id?.trim();
  const search = params.search?.trim();
  const stockStatus = isInventoryStockStatusFilter(params.stock_status)
    ? params.stock_status
    : undefined;

  return {
    branch_id: normalizedBranchId,
    ...(productId ? { product_id: productId } : {}),
    ...(locationId ? { location_id: locationId } : {}),
    ...(batchId ? { batch_id: batchId } : {}),
    ...(search ? { search } : {}),
    ...(stockStatus !== undefined ? { stock_status: stockStatus } : {}),
  };
}

function normalizeBalancesParams(
  params: ListInventoryBalancesParams
): ListInventoryBalancesParams {
  return {
    ...normalizeBalancesKeyParams(params),
    ...(params.page !== undefined ? { page: params.page } : {}),
    ...(params.page_size !== undefined ? { page_size: params.page_size } : {}),
  };
}

export function useInventoryBatchesQuery(
  params: InventoryBatchesQueryParams = {},
  options: UseInventoryQueryOptions = {}
) {
  const queryParams = normalizeBatchesParams(params);

  return useQuery({
    queryKey: inventoryKeys.batchList(queryParams),
    queryFn: () => listInventoryBatches(queryParams),
    enabled: options.enabled ?? true,
  });
}

export function useInventoryBalancesQuery(
  params: InventoryBalancesQueryParams,
  options: UseInventoryQueryOptions = {}
) {
  const queryParams = normalizeBalancesParams(params);
  const normalizedBranchId = queryParams.branch_id;

  return useQuery({
    queryKey: inventoryKeys.balanceList(queryParams),
    queryFn: () => listInventoryBalances(queryParams),
    placeholderData: keepPreviousDataForSameBranch(normalizedBranchId),
    enabled: Boolean(normalizedBranchId) && (options.enabled ?? true),
  });
}

export function useInventorySummaryQuery(
  params: InventorySummaryQueryParams,
  options: UseInventoryQueryOptions = {}
) {
  const normalizedBranchId = params.branch_id?.trim() ?? '';
  const normalizedProductId = params.product_id?.trim() ?? '';
  const queryParams: GetInventorySummaryParams = {
    branch_id: normalizedBranchId,
    product_id: normalizedProductId,
  };

  return useQuery({
    queryKey: inventoryKeys.summary(queryParams),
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

export function useInventoryTransactionsQuery(
  params: InventoryTransactionsQueryParams,
  options: UseInventoryQueryOptions = {}
) {
  const normalizedBranchId = params.branch_id.trim();
  const queryParams: ListInventoryTransactionsParams = {
    ...params,
    branch_id: normalizedBranchId,
  };

  return useQuery({
    queryKey: inventoryKeys.transactionList(queryParams),
    queryFn: () => listInventoryTransactions(queryParams),
    placeholderData: keepPreviousDataForSameBranch(normalizedBranchId),
    enabled: Boolean(normalizedBranchId) && (options.enabled ?? true),
  });
}

export function useAllInventoryLocationsQuery(
  params: AllInventoryLocationsQueryParams,
  options: UseInventoryQueryOptions = {}
) {
  const normalizedBranchId = params.branch_id.trim();
  const keyParams: AllInventoryLocationsKeyParams = {
    ...params,
    branch_id: normalizedBranchId,
  };

  return useQuery({
    queryKey: inventoryKeys.allLocationList(keyParams),
    queryFn: () => {
      if (!normalizedBranchId) {
        return Promise.reject(new Error('branch_id is required.'));
      }
      return fetchAllPages((page, pageSize) =>
        listInventoryLocations({ ...keyParams, page, page_size: pageSize })
      );
    },
    enabled: Boolean(normalizedBranchId) && (options.enabled ?? true),
  });
}

export function useAllInventoryBatchesQuery(
  params: AllInventoryBatchesQueryParams = {},
  options: UseInventoryQueryOptions = {}
) {
  const keyParams = normalizeBatchesKeyParams(params);

  return useQuery({
    queryKey: inventoryKeys.allBatchList(keyParams),
    queryFn: () =>
      fetchAllPages((page, pageSize) =>
        listInventoryBatches({ ...keyParams, page, page_size: pageSize })
      ),
    enabled: options.enabled ?? true,
  });
}

export function useAllInventoryBalancesQuery(
  params: AllInventoryBalancesQueryParams,
  options: UseInventoryQueryOptions = {}
) {
  const keyParams = normalizeBalancesKeyParams(params);
  const normalizedBranchId = keyParams.branch_id;

  return useQuery({
    queryKey: inventoryKeys.allBalanceList(keyParams),
    queryFn: () => {
      if (!normalizedBranchId) {
        return Promise.reject(new Error('branch_id is required.'));
      }
      return fetchAllPages((page, pageSize) =>
        listInventoryBalances({ ...keyParams, page, page_size: pageSize })
      );
    },
    enabled: Boolean(normalizedBranchId) && (options.enabled ?? true),
  });
}

export function useAllInventoryTransactionsQuery(
  params: AllInventoryTransactionsQueryParams,
  options: UseInventoryQueryOptions = {}
) {
  const normalizedBranchId = params.branch_id.trim();
  const keyParams: AllInventoryTransactionsKeyParams = {
    ...params,
    branch_id: normalizedBranchId,
  };

  return useQuery({
    queryKey: inventoryKeys.allTransactionList(keyParams),
    queryFn: () => {
      if (!normalizedBranchId) {
        return Promise.reject(new Error('branch_id is required.'));
      }
      return fetchAllPages((page, pageSize) =>
        listInventoryTransactions({ ...keyParams, page, page_size: pageSize })
      );
    },
    enabled: Boolean(normalizedBranchId) && (options.enabled ?? true),
  });
}

export function useReversalEligibility(branchId: string, enabled: boolean) {
  const query = useAllInventoryTransactionsQuery(
    { branch_id: branchId, type: 'REVERSAL' },
    { enabled }
  );
  const reversed = useMemo(
    () =>
      new Set(
        query.data
          ?.filter(
            (txn) =>
              txn.transaction_type === 'REVERSAL' && txn.branch_id === branchId
          )
          .map((txn) => txn.reverses_inventory_txn_id)
      ),
    [branchId, query.data]
  );
  const canReverse = (txn: InventoryTxn) =>
    enabled &&
    query.isSuccess &&
    !query.isFetching &&
    txn.branch_id === branchId &&
    txn.status === 'POSTED' &&
    isManuallyReversibleTxnType(txn.transaction_type) &&
    !reversed.has(txn.inventory_txn_id);
  return { query, canReverse, reversed };
}
