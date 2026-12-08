/**
 * Pharmacy ERP — Dashboard Query Key Factory
 *
 * Anchors directly on `DASHBOARD_OVERVIEW_QUERY_KEY` from `lib/dashboardCache.ts`
 * so cross-feature mutations (POS checkout, sales returns, deferred refunds,
 * stock adjustments, and BranchLocal Sync Now) automatically invalidate live
 * dashboard overview queries.
 */

import { DASHBOARD_OVERVIEW_QUERY_KEY } from '../../../lib/dashboardCache';

export const dashboardKeys = {
  all: DASHBOARD_OVERVIEW_QUERY_KEY,
  overview: (branchId?: string | null) =>
    [...DASHBOARD_OVERVIEW_QUERY_KEY, branchId?.trim() || 'all'] as const,
};
