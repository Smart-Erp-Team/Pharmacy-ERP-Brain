/**
 * Pharmacy ERP — Live Dashboard Overview MSW Request Handler
 *
 * Implements `GET /api/v1/dashboard/overview` across both `Cloud` and
 * `BranchLocal` runtime modes with strict mock auth (`401`), UUID validation
 * (`422`), and branch authorization (`403 FORBIDDEN_BRANCH`).
 *
 * Returns deterministic, realistic `MEDCARE` figures linked to the active mock
 * capabilities runtime and `localNodeHandlers` pending outbox count, with an
 * explicit test override helper (`setMockDashboardOverviewOverride`) and reset
 * hook (`resetMockDashboard`).
 */

import { http, HttpResponse } from 'msw';
import type {
  DashboardOverviewDto,
  ErrorCode,
  NormalizedApiErrorDetail,
  NormalizedApiErrorEnvelope,
  NormalizedCurrentUser,
  NormalizedDashboardOverview,
} from '../types/api';
import { getMockStockCounts } from './inventoryHandlers';
import { countActiveMockProducts } from './productHandlers';
import { countMockDraftOrders } from './salesHandlers';
import {
  getMockLocalNodeState,
  getMockSyncReconciliations,
} from './localNodeHandlers';
import {
  getMockCapabilities,
  MOCK_BRANCH_IDS,
  MOCK_CURRENCY_CODE,
  readMockAuthSession,
  resolveMockUserForCapabilities,
  toOrgBusinessDate,
} from './salesSeed';

const ZERO_UUID = '00000000-0000-0000-0000-000000000000';
const UUID_REGEX =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

type DashboardMetricsBaseline = Omit<
  NormalizedDashboardOverview,
  | 'runtime_mode'
  | 'branch_id'
  | 'currency_code'
  | 'as_of_business_date'
  | 'open_draft_orders_count'
  | 'active_products_count'
  | keyof ReturnType<typeof getMockStockCounts>
  | 'pending_sync_outbox_count'
  | 'pending_sync_reconciliations_count'
>;

const DOWNTOWN_BASELINE: DashboardMetricsBaseline = {
  today_sales_count: 14,
  today_gross_sales: 4285.5,
  today_refunded: 165.0,
  today_net_sales: 4120.5,
  month_sales_count: 312,
  month_gross_sales: 94820.75,
  month_refunded: 2410.25,
  month_net_sales: 92410.5,
  pending_refund_returns_count: 1,
};

const ALEXANDRIA_BASELINE: DashboardMetricsBaseline = {
  today_sales_count: 9,
  today_gross_sales: 2640.0,
  today_refunded: 95.5,
  today_net_sales: 2544.5,
  month_sales_count: 198,
  month_gross_sales: 58310.0,
  month_refunded: 1320.0,
  month_net_sales: 56990.0,
  pending_refund_returns_count: 2,
};

const ALL_BRANCHES_BASELINE: DashboardMetricsBaseline = {
  today_sales_count:
    DOWNTOWN_BASELINE.today_sales_count + ALEXANDRIA_BASELINE.today_sales_count,
  today_gross_sales:
    DOWNTOWN_BASELINE.today_gross_sales + ALEXANDRIA_BASELINE.today_gross_sales,
  today_refunded:
    DOWNTOWN_BASELINE.today_refunded + ALEXANDRIA_BASELINE.today_refunded,
  today_net_sales:
    DOWNTOWN_BASELINE.today_net_sales + ALEXANDRIA_BASELINE.today_net_sales,
  month_sales_count:
    DOWNTOWN_BASELINE.month_sales_count + ALEXANDRIA_BASELINE.month_sales_count,
  month_gross_sales:
    DOWNTOWN_BASELINE.month_gross_sales + ALEXANDRIA_BASELINE.month_gross_sales,
  month_refunded:
    DOWNTOWN_BASELINE.month_refunded + ALEXANDRIA_BASELINE.month_refunded,
  month_net_sales:
    DOWNTOWN_BASELINE.month_net_sales + ALEXANDRIA_BASELINE.month_net_sales,
  pending_refund_returns_count:
    DOWNTOWN_BASELINE.pending_refund_returns_count +
    ALEXANDRIA_BASELINE.pending_refund_returns_count,
};

const UNKNOWN_BRANCH_BASELINE: DashboardMetricsBaseline = {
  today_sales_count: 0,
  today_gross_sales: 0,
  today_refunded: 0,
  today_net_sales: 0,
  month_sales_count: 0,
  month_gross_sales: 0,
  month_refunded: 0,
  month_net_sales: 0,
  pending_refund_returns_count: 0,
};

let dashboardOverviewOverride: Partial<NormalizedDashboardOverview> | null =
  null;

/**
 * Overrides specific fields on the mock `GET /api/v1/dashboard/overview`
 * response so unit and component tests can assert exact values cleanly.
 * Pass `null` to clear any active override.
 */
export function setMockDashboardOverviewOverride(
  override: Partial<NormalizedDashboardOverview> | null
): void {
  dashboardOverviewOverride = override ? { ...override } : null;
}

/**
 * Resets mock dashboard overview state back to seeded defaults.
 */
export function resetMockDashboard(): void {
  dashboardOverviewOverride = null;
}

function createErrorResponse(
  status: number,
  code: ErrorCode,
  message: string,
  traceId: string,
  details: NormalizedApiErrorDetail[] = []
): Response {
  const envelope: NormalizedApiErrorEnvelope = {
    error: {
      code,
      message,
      details,
      trace_id: traceId,
    },
  };
  return HttpResponse.json(envelope, { status });
}

function isActorAuthorizedForBranch(
  actor: NormalizedCurrentUser,
  branchId: string
): boolean {
  if (actor.branch_scope === 'ALL') {
    return true;
  }
  return actor.branch_ids.includes(branchId);
}

function selectBaseline(branchId: string | null): DashboardMetricsBaseline {
  if (branchId === null) {
    return ALL_BRANCHES_BASELINE;
  }
  if (branchId === MOCK_BRANCH_IDS.DOWNTOWN) {
    return DOWNTOWN_BASELINE;
  }
  if (branchId === MOCK_BRANCH_IDS.ALEXANDRIA) {
    return ALEXANDRIA_BASELINE;
  }
  return UNKNOWN_BRANCH_BASELINE;
}

export const dashboardHandlers = [
  // GET /api/v1/dashboard/overview (Cloud + BranchLocal; authenticated + branch-authorized)
  http.get('*/api/v1/dashboard/overview', ({ request }) => {
    const session = readMockAuthSession();
    if (
      !session ||
      request.headers.get('Authorization') !== 'Bearer ' + session.access_token
    ) {
      return createErrorResponse(
        401,
        'UNAUTHORIZED',
        'A valid authenticated session is required to load dashboard overview KPIs.',
        'mock-trace-dashboard-overview-unauthorized'
      );
    }

    const capabilities = getMockCapabilities();
    const actor = resolveMockUserForCapabilities(
      session.baseUser,
      capabilities
    );

    const url = new URL(request.url);
    const rawBranchId = url.searchParams.get('branch_id');
    const requestedBranchId =
      rawBranchId !== null ? rawBranchId.trim() : undefined;

    if (requestedBranchId !== undefined && requestedBranchId.length > 0) {
      if (
        !UUID_REGEX.test(requestedBranchId) ||
        requestedBranchId === ZERO_UUID
      ) {
        return createErrorResponse(
          422,
          'VALIDATION_ERROR',
          'Dashboard overview query parameters failed validation.',
          'mock-trace-dashboard-overview-invalid-branch',
          [
            {
              field: 'branch_id',
              issue: 'Branch ID must be a valid non-empty UUID.',
            },
          ]
        );
      }

      if (!isActorAuthorizedForBranch(actor, requestedBranchId)) {
        return createErrorResponse(
          403,
          'FORBIDDEN_BRANCH',
          'You do not have access to dashboard KPIs for the requested branch.',
          'mock-trace-dashboard-overview-forbidden-branch'
        );
      }
    }

    const effectiveBranchId: string | null =
      requestedBranchId && requestedBranchId.length > 0
        ? requestedBranchId
        : actor.branch_scope === 'ASSIGNED' && actor.branch_ids.length === 1
          ? (actor.branch_ids[0] ?? null)
          : null;

    const baseline = selectBaseline(effectiveBranchId);
    const localNodeState = getMockLocalNodeState();
    const pendingSyncOutboxCount =
      capabilities.runtime_mode === 'BranchLocal' && localNodeState.is_enrolled
        ? localNodeState.pending_outbox_count
        : 0;
    const pendingSyncReconciliationsCount =
      capabilities.runtime_mode === 'Cloud'
        ? getMockSyncReconciliations().filter(
            (item) => item.reconciliation_status === 'PENDING_REVIEW'
          ).length
        : 0;

    const businessDate = toOrgBusinessDate(new Date());
    const scope = effectiveBranchId
      ? [effectiveBranchId]
      : actor.branch_scope === 'ALL'
        ? null
        : actor.branch_ids;
    const computed: NormalizedDashboardOverview = {
      runtime_mode: capabilities.runtime_mode,
      branch_id: effectiveBranchId,
      currency_code: MOCK_CURRENCY_CODE,
      as_of_business_date: businessDate,
      active_products_count: countActiveMockProducts(),
      ...getMockStockCounts(scope, businessDate),
      ...baseline,
      open_draft_orders_count: countMockDraftOrders(scope),
      pending_sync_outbox_count: pendingSyncOutboxCount,
      pending_sync_reconciliations_count: pendingSyncReconciliationsCount,
    };

    const dto: DashboardOverviewDto = dashboardOverviewOverride
      ? {
          ...computed,
          ...dashboardOverviewOverride,
        }
      : computed;

    return HttpResponse.json(dto, { status: 200 });
  }),
];
