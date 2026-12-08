/**
 * Pharmacy ERP — Live Dashboard Overview TanStack Query Hook
 *
 * Server state for `GET /api/v1/dashboard/overview` stays exclusively in
 * TanStack Query (never copied into Zustand or `useState`).
 */

import { useQuery, type UseQueryResult } from '@tanstack/react-query';
import type { NormalizedDashboardOverview } from '../../../types/api';
import { getDashboardOverview } from '../api/dashboardApi';
import { dashboardKeys } from './dashboardKeys';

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
    enabled: options?.enabled ?? true,
  });
}
