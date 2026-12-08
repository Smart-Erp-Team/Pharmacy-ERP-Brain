/**
 * Pharmacy ERP — Shared Dashboard Cache Keys & Invalidation Helper
 *
 * Shared by `features/sales` (and `features/dashboard` / `features/inventory`)
 * so POS checkout, sales returns, and deferred refund settlements invalidate
 * cached dashboard overview KPIs without cross-feature imports
 * (`STRUCTURE.md §§1, 2, 5`).
 */

import type { QueryClient } from '@tanstack/react-query';

export const DASHBOARD_OVERVIEW_QUERY_KEY = ['dashboard', 'overview'] as const;

/**
 * Invalidates all cached dashboard overview queries affected by sales,
 * return, or deferred refund mutations.
 */
export async function invalidateDashboardOverviewQueries(
  queryClient: QueryClient
): Promise<void> {
  await queryClient.invalidateQueries({
    queryKey: DASHBOARD_OVERVIEW_QUERY_KEY,
  });
}
