/**
 * Pharmacy ERP — Live Dashboard Overview API Client (Stage 2)
 *
 * Pure async transport & contract-normalization layer for `/dashboard/overview`:
 *  - `getDashboardOverview`: `GET /dashboard/overview` -> `NormalizedDashboardOverview`
 *
 * Contains zero React code.
 */

import { apiClient, toInvalidResponseError } from './client';
import { normalizeDashboardOverview } from './dashboardNormalizers';
import { ContractValidationError } from './normalizers';
import type {
  DashboardOverviewQueryParams,
  NormalizedDashboardOverview,
} from '../../types/api';

export type { DashboardOverviewQueryParams };

const DASHBOARD_OVERVIEW_ENDPOINT = '/dashboard/overview';

/**
 * Fetches live workspace overview KPIs for all authorized branches or a
 * specific `branch_id` via the single shared `apiClient`.
 */
export async function getDashboardOverview(
  params?: DashboardOverviewQueryParams
): Promise<NormalizedDashboardOverview> {
  const branchId = params?.branch_id?.trim();
  const queryParams: DashboardOverviewQueryParams = branchId
    ? { branch_id: branchId }
    : {};

  const { data, status } = await apiClient.get<unknown>(
    DASHBOARD_OVERVIEW_ENDPOINT,
    { params: queryParams }
  );

  try {
    const overview = normalizeDashboardOverview(
      data,
      DASHBOARD_OVERVIEW_ENDPOINT
    );
    if (branchId && overview.branch_id !== branchId)
      throw new ContractValidationError(
        'Dashboard response belongs to a different branch.',
        DASHBOARD_OVERVIEW_ENDPOINT
      );
    return overview;
  } catch (error: unknown) {
    if (error instanceof ContractValidationError) {
      throw toInvalidResponseError(error, status);
    }
    throw error;
  }
}
