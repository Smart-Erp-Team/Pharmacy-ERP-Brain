/**
 * Pharmacy ERP — Shared Inventory Cache Keys & Invalidation Helper
 *
 * Shared by `features/inventory`, `features/sales`, `features/products`, and
 * upcoming Stage 3 Purchasing mutations so balances, batches, summaries,
 * transactions, dashboard overview, barcode lookups, and local-node status
 * stay synchronized without cross-feature deep imports
 * (`STRUCTURE.md §§1, 2, 5`).
 */

import type { QueryClient } from '@tanstack/react-query';
import { invalidateDashboardOverviewQueries } from './dashboardCache';

export const INVENTORY_CACHE_ROOT = ['inventory'] as const;

export const INVENTORY_BALANCES_KEY = ['inventory', 'balances'] as const;

export const INVENTORY_BATCHES_KEY = ['inventory', 'batches'] as const;

export const INVENTORY_SUMMARY_KEY = ['inventory', 'summary'] as const;

export const INVENTORY_TRANSACTIONS_KEY = [
  'inventory',
  'transactions',
] as const;

export const PRODUCT_BARCODES_KEY = ['products', 'barcode'] as const;

export const LOCAL_NODE_CACHE_ROOT = ['local-node'] as const;

export interface InvalidateInventoryMutationOptions {
  readonly includeDashboard?: boolean;
  readonly includeBarcodes?: boolean;
  readonly includeLocalNode?: boolean;
}

/**
 * Invalidates inventory balances, batches, summaries, and ledger transactions
 * plus optionally dashboard overview, barcode lookups, and local-node status.
 * Ready for both Stage 2 Inventory/Sales and Stage 3 Purchasing receipts/returns.
 */
export async function invalidateInventoryMutationQueries(
  queryClient: QueryClient,
  options: InvalidateInventoryMutationOptions = {}
): Promise<void> {
  const {
    includeDashboard = true,
    includeBarcodes = true,
    includeLocalNode = true,
  } = options;
  await Promise.all([
    queryClient.invalidateQueries({ queryKey: INVENTORY_BALANCES_KEY }),
    queryClient.invalidateQueries({ queryKey: INVENTORY_BATCHES_KEY }),
    queryClient.invalidateQueries({ queryKey: INVENTORY_SUMMARY_KEY }),
    queryClient.invalidateQueries({ queryKey: INVENTORY_TRANSACTIONS_KEY }),
    includeDashboard ? invalidateDashboardOverviewQueries(queryClient) : null,
    includeBarcodes
      ? queryClient.invalidateQueries({ queryKey: PRODUCT_BARCODES_KEY })
      : null,
    includeLocalNode
      ? queryClient.invalidateQueries({ queryKey: LOCAL_NODE_CACHE_ROOT })
      : null,
  ]);
}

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
