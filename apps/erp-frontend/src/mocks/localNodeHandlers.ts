import { canRetrySync, isAllowedBranch } from '../lib/auth/permissions';
import { http, HttpResponse } from 'msw';
import { isPlainRecord } from '../lib/api/normalizers';
import type {
  ActivateLocalNodeResponse,
  ErrorCode,
  LocalNodeResetResponse,
  LocalNodeStatusDto,
  LocalNodeSyncNowResponse,
  NormalizedApiErrorDetail,
  NormalizedApiErrorEnvelope,
  SyncOperationResultDto,
} from '../types/api';
import {
  getMockCapabilities,
  MOCK_BRANCH_IDS,
  ORGANIZATION_ID,
  readMockAuthSession,
  resolveMockUserForCapabilities,
  clearMockAuthSession,
} from './salesSeed';

export interface MockLocalNodeState {
  staticEnrollment?: boolean;
  is_enrolled: boolean;
  organization_id: string;
  organization_code: string;
  branch_id: string;
  branch_code: string;
  branch_name: string;
  cloud_base_url: string;
  last_bootstrap_at: string | null;
  pending_outbox_count: number;
  conflict_halted: boolean;
  had_transient_failure: boolean;
}

const DEFAULT_LOCAL_NODE_STATE: MockLocalNodeState = {
  is_enrolled: true,
  organization_id: ORGANIZATION_ID,
  organization_code: 'MEDCARE',
  branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
  branch_code: 'MED-DT',
  branch_name: 'MedCare - Downtown Flagship',
  cloud_base_url: 'http://localhost:5001',
  last_bootstrap_at: '2026-12-07T18:00:00+00:00',
  pending_outbox_count: 0,
  conflict_halted: false,
  had_transient_failure: false,
};

let localNodeState: MockLocalNodeState = { ...DEFAULT_LOCAL_NODE_STATE };
let redeemedTokens: string[] = [];

export function resetMockLocalNode(): void {
  localNodeState = { ...DEFAULT_LOCAL_NODE_STATE };
  redeemedTokens = [];
}

export function setMockLocalNodeState(
  partial: Partial<MockLocalNodeState>
): MockLocalNodeState {
  localNodeState = {
    ...localNodeState,
    ...partial,
  };
  return { ...localNodeState };
}

export function getMockLocalNodeState(): MockLocalNodeState {
  return { ...localNodeState };
}

function createMockErrorEnvelope(
  code: ErrorCode,
  message: string,
  traceId: string,
  details: NormalizedApiErrorDetail[] = []
): NormalizedApiErrorEnvelope {
  return {
    error: {
      code,
      message,
      details,
      trace_id: traceId,
    },
  };
}

function isBranchLocalRequest(request: Request): boolean {
  if (getMockCapabilities().runtime_mode === 'BranchLocal') {
    return true;
  }
  try {
    return new URL(request.url).port === '5002';
  } catch {
    return false;
  }
}

function branchLocalOnlyNotFound(path: string): Response {
  return HttpResponse.json(
    createMockErrorEnvelope(
      'NOT_FOUND',
      `Endpoint ${path} is only available in BranchLocal runtime mode.`,
      'mock-trace-local-node-cloud-404'
    ),
    { status: 404 }
  );
}

function isValidHttpUrl(value: string): boolean {
  try {
    const parsed = new URL(value);
    return parsed.protocol === 'http:' || parsed.protocol === 'https:';
  } catch {
    return false;
  }
}

export const localNodeHandlers = [
  // GET /api/v1/local-node/status ([AllowAnonymous])
  http.get('*/api/v1/local-node/status', ({ request }) => {
    if (!isBranchLocalRequest(request)) {
      return branchLocalOnlyNotFound('/api/v1/local-node/status');
    }

    const dto: LocalNodeStatusDto = {
      runtime_mode: 'BranchLocal',
      is_enrolled: localNodeState.is_enrolled,
      organization_id: localNodeState.is_enrolled
        ? localNodeState.organization_id
        : null,
      branch_id: localNodeState.is_enrolled ? localNodeState.branch_id : null,
      branch_code: localNodeState.is_enrolled
        ? localNodeState.branch_code
        : null,
      branch_name: localNodeState.is_enrolled
        ? localNodeState.branch_name
        : null,
      cloud_base_url: localNodeState.is_enrolled
        ? localNodeState.cloud_base_url
        : null,
      last_bootstrap_at: localNodeState.is_enrolled
        ? localNodeState.last_bootstrap_at
        : null,
      pending_outbox_count: localNodeState.is_enrolled
        ? localNodeState.pending_outbox_count
        : 0,
    };

    return HttpResponse.json(dto, { status: 200 });
  }),

  // POST /api/v1/local-node/activate ([AllowAnonymous])
  http.post('*/api/v1/local-node/activate', async ({ request }) => {
    if (!isBranchLocalRequest(request)) {
      return branchLocalOnlyNotFound('/api/v1/local-node/activate');
    }

    const body: unknown = await request.json().catch(() => null);
    if (!isPlainRecord(body)) {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'MALFORMED_REQUEST',
          'Activation request body must be a JSON object.',
          'mock-trace-local-node-activate-malformed'
        ),
        { status: 400 }
      );
    }

    const details: NormalizedApiErrorDetail[] = [];
    const rawToken = typeof body.token === 'string' ? body.token.trim() : '';
    if (rawToken.length === 0) {
      details.push({
        field: 'token',
        issue: 'Enrollment token is required.',
      });
    }

    let resolvedCloudBaseUrl = localNodeState.cloud_base_url;
    if (body.cloud_base_url !== undefined && body.cloud_base_url !== null) {
      if (typeof body.cloud_base_url !== 'string') {
        details.push({
          field: 'cloud_base_url',
          issue: 'Cloud base URL must be a valid http or https URL.',
        });
      } else {
        const trimmedUrl = body.cloud_base_url.trim();
        if (trimmedUrl.length > 0) {
          if (!isValidHttpUrl(trimmedUrl)) {
            details.push({
              field: 'cloud_base_url',
              issue: 'Cloud base URL must be a valid http or https URL.',
            });
          } else {
            resolvedCloudBaseUrl = trimmedUrl.replace(/\/+$/, '');
          }
        }
      }
    }

    if (details.length > 0) {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'VALIDATION_ERROR',
          'Activation request failed validation.',
          'mock-trace-local-node-activate-validation',
          details
        ),
        { status: 422 }
      );
    }

    if (
      rawToken === 'invalid-token' ||
      rawToken === 'expired-token' ||
      redeemedTokens.includes(rawToken)
    ) {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'UNAUTHORIZED',
          'Enrollment token is invalid, expired, or has already been redeemed.',
          'mock-trace-local-node-activate-unauthorized'
        ),
        { status: 401 }
      );
    }

    if (rawToken === 'cloud-unreachable') {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'CONFLICT',
          'Unable to reach Cloud API to redeem enrollment token. Verify cloud_base_url and network connectivity.',
          'mock-trace-local-node-activate-cloud-unreachable'
        ),
        { status: 409 }
      );
    }

    const nowIso = new Date().toISOString();
    const credentialExpiresAt = new Date(
      Date.now() + 90 * 24 * 60 * 60 * 1000
    ).toISOString();

    redeemedTokens.push(rawToken);
    localNodeState = {
      ...localNodeState,
      is_enrolled: true,
      cloud_base_url: resolvedCloudBaseUrl,
      last_bootstrap_at: nowIso,
    };

    const response: ActivateLocalNodeResponse = {
      organization_id: localNodeState.organization_id,
      organization_code: localNodeState.organization_code,
      branch_id: localNodeState.branch_id,
      branch_code: localNodeState.branch_code,
      branch_name: localNodeState.branch_name,
      cloud_base_url: resolvedCloudBaseUrl,
      credential_expires_at: credentialExpiresAt,
      bootstrap_applied: true,
      synced_at: nowIso,
      employees_synced: 13,
      users_synced: 12,
      categories_synced: 25,
      products_synced: 91,
      product_uoms_synced: 210,
      locations_synced: 5,
      reorder_rules_synced: 40,
      inventory_batches_synced: 42,
      stock_balances_synced: 48,
      sales_orders_synced: 20,
      sales_invoices_synced: 13,
      sales_payments_synced: 13,
      sales_returns_synced: 5,
      sales_refunds_synced: 4,
      inventory_txns_synced: 56,
    };

    return HttpResponse.json(response, { status: 200 });
  }),

  // POST /api/v1/local-node/sync-now (Admin, Pharmacist + enrolled branch)
  http.post('*/api/v1/local-node/sync-now', ({ request }) => {
    if (!isBranchLocalRequest(request)) {
      return branchLocalOnlyNotFound('/api/v1/local-node/sync-now');
    }

    const session = readMockAuthSession();
    if (
      !session ||
      request.headers.get('Authorization') !== 'Bearer ' + session.access_token
    ) {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'UNAUTHORIZED',
          'Authentication is required to trigger local-node sync.',
          'mock-trace-local-node-sync-unauthorized'
        ),
        { status: 401 }
      );
    }

    const role = session.baseUser.role;
    if (role !== 'Admin' && role !== 'Pharmacist') {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'FORBIDDEN',
          'Only Admin or Pharmacist roles may trigger immediate branch sync.',
          'mock-trace-local-node-sync-forbidden'
        ),
        { status: 403 }
      );
    }

    if (!localNodeState.is_enrolled) {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'CONFLICT',
          'Local node is not enrolled. Activate the branch node before syncing.',
          'mock-trace-local-node-sync-not-enrolled'
        ),
        { status: 409 }
      );
    }

    if (
      session.baseUser.organization_id !== localNodeState.organization_id ||
      !isAllowedBranch(
        resolveMockUserForCapabilities(session.baseUser),
        localNodeState.branch_id
      )
    ) {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'FORBIDDEN_BRANCH',
          'Branch access denied.',
          'mock-sync-branch'
        ),
        { status: 403 }
      );
    }
    const hadFailureOrConflict =
      localNodeState.conflict_halted || localNodeState.had_transient_failure;
    const syncedOperationsCount = hadFailureOrConflict
      ? 0
      : localNodeState.pending_outbox_count;
    const remainingOutboxCount = hadFailureOrConflict
      ? localNodeState.pending_outbox_count
      : 0;

    localNodeState = {
      ...localNodeState,
      pending_outbox_count: remainingOutboxCount,
    };

    const response: LocalNodeSyncNowResponse = {
      executed: true,
      synced_operations_count: syncedOperationsCount,
      conflict_halted: localNodeState.conflict_halted,
      pull_pages_applied: hadFailureOrConflict ? 0 : 1,
      bootstrap_applied: false,
      had_transient_failure: localNodeState.had_transient_failure,
      pending_outbox_count: remainingOutboxCount,
    };

    return HttpResponse.json(response, { status: 200 });
  }),

  // POST /api/v1/local-node/reset (Admin, enrolled branch)
  http.post('*/api/v1/local-node/reset', ({ request }) => {
    if (!isBranchLocalRequest(request)) {
      return branchLocalOnlyNotFound('/api/v1/local-node/reset');
    }

    const session = readMockAuthSession();
    if (
      !session ||
      request.headers.get('Authorization') !== 'Bearer ' + session.access_token
    )
      return HttpResponse.json(
        createMockErrorEnvelope(
          'UNAUTHORIZED',
          'Sign in required.',
          'mock-reset-auth'
        ),
        { status: 401 }
      );
    if (
      session.baseUser.role !== 'Admin' ||
      session.baseUser.organization_id !== localNodeState.organization_id
    )
      return HttpResponse.json(
        createMockErrorEnvelope(
          'FORBIDDEN',
          'Admin required.',
          'mock-reset-role'
        ),
        { status: 403 }
      );
    if (
      !localNodeState.is_enrolled ||
      !isAllowedBranch(
        resolveMockUserForCapabilities(session.baseUser),
        localNodeState.branch_id
      )
    )
      return HttpResponse.json(
        createMockErrorEnvelope(
          'FORBIDDEN_BRANCH',
          'No access to enrolled branch.',
          'mock-reset-branch'
        ),
        { status: 403 }
      );
    const count = localNodeState.pending_outbox_count;
    if (
      count > 0 &&
      (localNodeState.conflict_halted || localNodeState.had_transient_failure)
    )
      return HttpResponse.json(
        createMockErrorEnvelope(
          'CONFLICT',
          localNodeState.conflict_halted
            ? 'Sync conflict prevents reset.'
            : 'Cloud unavailable. Cannot reset.',
          'mock-reset-conflict',
          [
            {
              field: 'pending_outbox_count',
              issue:
                count + ' unsynced offline operation(s) remain in SYNC_OUTBOX.',
            },
          ]
        ),
        { status: 409 }
      );
    localNodeState = {
      ...localNodeState,
      is_enrolled: Boolean(localNodeState.staticEnrollment),
      last_bootstrap_at: null,
      pending_outbox_count: 0,
      conflict_halted: false,
      had_transient_failure: false,
    };

    clearMockAuthSession();
    const response: LocalNodeResetResponse = {
      reset: true,
      local_data_cleared: true,
      synced_operations_count: count,
      is_enrolled: localNodeState.is_enrolled,
      message: localNodeState.is_enrolled
        ? 'Local data cleared. Static enrollment remains configured.'
        : 'Local node enrollment state cleared. The node is ready for fresh activation via POST /api/v1/local-node/activate.',
    };

    return HttpResponse.json(response, { status: 200 });
  }),

  // POST /api/v1/sync/operations/:operationId/retry (Cloud Org Admin + sync:retry)
  http.post(
    '*/api/v1/sync/operations/:operationId/retry',
    async ({ params, request }) => {
      if (isBranchLocalRequest(request)) {
        return HttpResponse.json(
          createMockErrorEnvelope(
            'NOT_FOUND',
            'Endpoint /api/v1/sync/operations/{operationId}/retry is only available in Cloud runtime mode.',
            'mock-trace-sync-retry-local-404'
          ),
          { status: 404 }
        );
      }

      const session = readMockAuthSession();
      if (
        !session ||
        request.headers.get('Authorization') !==
          'Bearer ' + session.access_token
      ) {
        return HttpResponse.json(
          createMockErrorEnvelope(
            'UNAUTHORIZED',
            'Authentication is required to retry sync operations.',
            'mock-trace-sync-retry-401'
          ),
          { status: 401 }
        );
      }

      const resolvedUser = resolveMockUserForCapabilities(session.baseUser);
      if (!canRetrySync('Cloud', resolvedUser)) {
        return HttpResponse.json(
          createMockErrorEnvelope(
            'FORBIDDEN',
            'Cloud Org Admin with sync:retry scope is required.',
            'mock-trace-sync-retry-403'
          ),
          { status: 403 }
        );
      }

      const operationId = String(params.operationId ?? '').trim();
      const body: unknown = await request.json().catch(() => null);
      const reason =
        isPlainRecord(body) && typeof body.reason === 'string'
          ? body.reason.trim()
          : '';
      if (reason.length < 3 || reason.length > 500) {
        return HttpResponse.json(
          createMockErrorEnvelope(
            'VALIDATION_ERROR',
            'Retry reason must be between 3 and 500 characters.',
            'mock-trace-sync-retry-422',
            [
              {
                field: 'reason',
                issue: 'Reason must be between 3 and 500 characters.',
              },
            ]
          ),
          { status: 422 }
        );
      }

      const result: SyncOperationResultDto = {
        operation_id: operationId,
        branch_sequence: 42,
        status: 'APPLIED',
        expected_next_sequence: 43,
        conflict_code: null,
        message: 'Conflicted operation reprocessed and applied successfully.',
        details: [],
      };
      return HttpResponse.json(result, { status: 200 });
    }
  ),
];
