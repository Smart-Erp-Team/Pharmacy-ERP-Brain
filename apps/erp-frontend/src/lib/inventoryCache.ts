/**
 * Pharmacy ERP — Shared Inventory Cache Keys & Invalidation Helper
 *
 * Shared by `features/inventory` and `features/sales` so POS checkout and
 * sales returns invalidate stock balances, product stock summaries, and
 * inventory ledger transactions without cross-feature deep imports
 * (`STRUCTURE.md §§1, 2, 5`).
 */

import type { QueryClient } from '@tanstack/react-query';

export const INVENTORY_CACHE_ROOT = ['inventory'] as const;

export const INVENTORY_BALANCES_KEY = ['inventory', 'balances'] as const;

export const INVENTORY_SUMMARY_KEY = ['inventory', 'summary'] as const;

export const INVENTORY_TRANSACTIONS_KEY = [
  'inventory',
  'transactions',
] as const;

/**
 * Invalidates all cached inventory balances, summaries, and ledger transactions
 * affected by an atomic POS checkout (`SALE_ISSUE`) or sales return
 * (`SALES_RETURN_IN` / `SCRAP_OUT`).
 */
export async function invalidateInventoryAfterSalesMutation(
  queryClient: QueryClient
): Promise<void> {
  await Promise.all([
    queryClient.invalidateQueries({ queryKey: INVENTORY_BALANCES_KEY }),
    queryClient.invalidateQueries({ queryKey: INVENTORY_SUMMARY_KEY }),
    queryClient.invalidateQueries({ queryKey: INVENTORY_TRANSACTIONS_KEY }),
  ]);
}
