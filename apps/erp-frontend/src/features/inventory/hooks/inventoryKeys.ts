import {
  INVENTORY_BALANCES_KEY,
  INVENTORY_CACHE_ROOT,
  INVENTORY_SUMMARY_KEY,
  INVENTORY_TRANSACTIONS_KEY,
} from '../../../lib/inventoryCache';
import type {
  GetInventorySummaryParams,
  ListInventoryBalancesParams,
  ListInventoryBatchesParams,
  ListInventoryLocationsParams,
  ListInventoryTransactionsParams,
} from '../api/inventoryApi';

export type AllInventoryLocationsKeyParams = Omit<
  ListInventoryLocationsParams,
  'page' | 'page_size'
>;
export type AllInventoryBatchesKeyParams = Omit<
  ListInventoryBatchesParams,
  'page' | 'page_size'
>;
export type AllInventoryBalancesKeyParams = Omit<
  ListInventoryBalancesParams,
  'page' | 'page_size'
>;
export type AllInventoryTransactionsKeyParams = Omit<
  ListInventoryTransactionsParams,
  'page' | 'page_size'
>;

export const inventoryKeys = {
  all: INVENTORY_CACHE_ROOT,
  locations: () => [...inventoryKeys.all, 'locations'] as const,
  locationLists: () => [...inventoryKeys.locations(), 'list'] as const,
  locationList: (params: ListInventoryLocationsParams) =>
    [...inventoryKeys.locationLists(), params] as const,
  allLocationList: (params: AllInventoryLocationsKeyParams) =>
    [...inventoryKeys.locationLists(), 'all', params] as const,
  batches: () => [...inventoryKeys.all, 'batches'] as const,
  batchLists: () => [...inventoryKeys.batches(), 'list'] as const,
  batchList: (params: ListInventoryBatchesParams = {}) =>
    [...inventoryKeys.batchLists(), params] as const,
  allBatchList: (params: AllInventoryBatchesKeyParams = {}) =>
    [...inventoryKeys.batchLists(), 'all', params] as const,
  balances: () => INVENTORY_BALANCES_KEY,
  balanceLists: () => [...inventoryKeys.balances(), 'list'] as const,
  balanceList: (params: ListInventoryBalancesParams) =>
    [...inventoryKeys.balanceLists(), params] as const,
  allBalanceList: (params: AllInventoryBalancesKeyParams) =>
    [...inventoryKeys.balanceLists(), 'all', params] as const,
  summaries: () => INVENTORY_SUMMARY_KEY,
  summary: (params: GetInventorySummaryParams) =>
    [...inventoryKeys.summaries(), params] as const,
  transactions: () => INVENTORY_TRANSACTIONS_KEY,
  transactionLists: () => [...inventoryKeys.transactions(), 'list'] as const,
  transactionList: (params: ListInventoryTransactionsParams) =>
    [...inventoryKeys.transactionLists(), params] as const,
  allTransactionList: (params: AllInventoryTransactionsKeyParams) =>
    [...inventoryKeys.transactionLists(), 'all', params] as const,
};
