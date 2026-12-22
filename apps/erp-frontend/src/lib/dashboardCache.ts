/**
 * Pharmacy ERP — Shared Dashboard Cache Keys & Invalidation Helper
 *
 * Shared by `features/sales` (and `features/dashboard` / `features/inventory`)
 * so POS checkout, sales returns, and deferred refund settlements invalidate
 * cached dashboard overview KPIs without cross-feature imports
 * (`STRUCTURE.md §§1, 2, 5`).
 */

import type { NormalizedDashboardOverview } from '../types/api';
import { getDashboardOverview } from './api/dashboardApi';
import {
  keepPreviousData,
  useQuery,
  type UseQueryResult,
  type QueryClient,
} from '@tanstack/react-query';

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

export const dashboardKeys = {
  all: DASHBOARD_OVERVIEW_QUERY_KEY,
  overview: (branchId?: string | null) =>
    [...DASHBOARD_OVERVIEW_QUERY_KEY, branchId?.trim() || 'all'] as const,
};

export interface UseDashboardOverviewQueryOptions {
  readonly enabled?: boolean;
}

/**
 * Fetches live workspace overview KPIs scoped to `branchId` (or all authorized
 * branches when `branchId` is omitted, `null`, or blank).
 */
export function useDashboardOverviewQuery(
  branchId?: string | null,
  options?: UseDashboardOverviewQueryOptions
): UseQueryResult<NormalizedDashboardOverview, Error> {
  const normalizedBranchId = branchId?.trim() || undefined;

  return useQuery<NormalizedDashboardOverview, Error>({
    queryKey: dashboardKeys.overview(normalizedBranchId),
    queryFn: () =>
      getDashboardOverview(
        normalizedBranchId ? { branch_id: normalizedBranchId } : undefined
      ),
    placeholderData: keepPreviousData,
    enabled: options?.enabled ?? true,
  });
}
