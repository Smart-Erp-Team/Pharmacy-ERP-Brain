import { QueryClient } from '@tanstack/react-query';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import {
  INVENTORY_BALANCES_KEY,
  INVENTORY_CACHE_ROOT,
  INVENTORY_SUMMARY_KEY,
  INVENTORY_TRANSACTIONS_KEY,
  invalidateInventoryAfterSalesMutation,
} from './inventoryCache';

describe('inventoryCache', () => {
  let queryClient: QueryClient;

  beforeEach(() => {
    queryClient = new QueryClient({
      defaultOptions: {
        queries: {
          retry: false,
          gcTime: Infinity,
        },
      },
    });
  });

  afterEach(() => {
    queryClient.clear();
  });

  it('exports canonical inventory query key prefixes matching inventoryKeys', () => {
    expect(INVENTORY_CACHE_ROOT).toEqual(['inventory']);
    expect(INVENTORY_BALANCES_KEY).toEqual(['inventory', 'balances']);
    expect(INVENTORY_SUMMARY_KEY).toEqual(['inventory', 'summary']);
    expect(INVENTORY_TRANSACTIONS_KEY).toEqual(['inventory', 'transactions']);
  });

  it('invalidates balances, summary, and transactions queries while leaving locations, batches, and catalog untouched', async () => {
    const branchId = '11111111-2222-4111-8111-000000000001';
    const productId = '6dbdb1a7-c723-da4c-8e0e-b067c18bc710';

    const balancePageKey = [
      ...INVENTORY_BALANCES_KEY,
      'list',
      { branch_id: branchId, page: 1, page_size: 25 },
    ] as const;
    const allBalancesKey = [
      ...INVENTORY_BALANCES_KEY,
      'list',
      'all',
      { branch_id: branchId },
    ] as const;
    const summaryKey = [
      ...INVENTORY_SUMMARY_KEY,
      { branch_id: branchId, product_id: productId },
    ] as const;
    const transactionsKey = [
      ...INVENTORY_TRANSACTIONS_KEY,
      'list',
      { branch_id: branchId, page: 1, page_size: 25 },
    ] as const;
    const locationsKey = [
      ...INVENTORY_CACHE_ROOT,
      'locations',
      'list',
      { branch_id: branchId },
    ] as const;
    const batchesKey = [
      ...INVENTORY_CACHE_ROOT,
      'batches',
      'list',
      {},
    ] as const;
    const productsKey = ['products', 'list', {}] as const;

    queryClient.setQueryData(balancePageKey, { items: [] });
    queryClient.setQueryData(allBalancesKey, []);
    queryClient.setQueryData(summaryKey, { total_available_qty_base: 280 });
    queryClient.setQueryData(transactionsKey, { items: [] });
    queryClient.setQueryData(locationsKey, { items: [] });
    queryClient.setQueryData(batchesKey, { items: [] });
    queryClient.setQueryData(productsKey, { items: [] });

    await invalidateInventoryAfterSalesMutation(queryClient);

    expect(queryClient.getQueryState(balancePageKey)?.isInvalidated).toBe(true);
    expect(queryClient.getQueryState(allBalancesKey)?.isInvalidated).toBe(true);
    expect(queryClient.getQueryState(summaryKey)?.isInvalidated).toBe(true);
    expect(queryClient.getQueryState(transactionsKey)?.isInvalidated).toBe(
      true
    );

    expect(queryClient.getQueryState(locationsKey)?.isInvalidated).toBe(false);
    expect(queryClient.getQueryState(batchesKey)?.isInvalidated).toBe(false);
    expect(queryClient.getQueryState(productsKey)?.isInvalidated).toBe(false);
  });
});
