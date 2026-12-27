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
  NormalizedSyncConflictItem,
  NormalizedSyncConflictReconciliation,
  NormalizedSyncDiscardOperationResponse,
  NormalizedSyncParkOperationResponse,
  ReauthorizeLocalNodeResponse,
  SyncConflictStatusFilter,
  SyncOperationResultDto,
  SyncReconciliationStatus,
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
  credential_expires_at: string | null;
  auth_failed: boolean;
  last_sync_error_code: string | null;
  last_sync_error_message: string | null;
  parked_outbox_count: number;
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
  credential_expires_at: '2027-01-26T18:00:00+00:00',
  auth_failed: false,
  last_sync_error_code: null,
  last_sync_error_message: null,
  parked_outbox_count: 0,
  conflict_halted: false,
  had_transient_failure: false,
};

let localNodeState: MockLocalNodeState = { ...DEFAULT_LOCAL_NODE_STATE };
let redeemedTokens: string[] = [];
let mockSyncConflicts: NormalizedSyncConflictItem[] = [];
let mockSyncReconciliations: NormalizedSyncConflictReconciliation[] = [];

export function resetMockLocalNode(): void {
  localNodeState = { ...DEFAULT_LOCAL_NODE_STATE };
  redeemedTokens = [];
  mockSyncConflicts = [];
  mockSyncReconciliations = [];
}

export function setMockSyncConflicts(
  items: readonly NormalizedSyncConflictItem[]
): void {
  mockSyncConflicts = items.map((item) => ({
    ...item,
    document_summary: { ...item.document_summary },
  }));
}

export function setMockSyncReconciliations(
  items: readonly NormalizedSyncConflictReconciliation[]
): void {
  mockSyncReconciliations = items.map((item) => ({ ...item }));
}

export function getMockSyncConflicts(): NormalizedSyncConflictItem[] {
  return mockSyncConflicts.map((item) => ({
    ...item,
    document_summary: { ...item.document_summary },
  }));
}

export function getMockSyncReconciliations(): NormalizedSyncConflictReconciliation[] {
  return mockSyncReconciliations.map((item) => ({ ...item }));
}

function ensureCloudSyncAdmin(
  request: Request
):
  | { ok: true; userId: string; organizationId: string }
  | { ok: false; response: Response } {
  if (isBranchLocalRequest(request)) {
    return {
      ok: false,
      response: HttpResponse.json(
        createMockErrorEnvelope(
          'NOT_FOUND',
          'Sync admin endpoints are only available in Cloud runtime mode.',
          'mock-trace-sync-admin-local-404'
        ),
        { status: 404 }
      ),
    };
  }
  const session = readMockAuthSession();
  if (
    !session ||
    request.headers.get('Authorization') !== 'Bearer ' + session.access_token
  ) {
    return {
      ok: false,
      response: HttpResponse.json(
        createMockErrorEnvelope(
          'UNAUTHORIZED',
          'Authentication is required to manage sync operations.',
          'mock-trace-sync-admin-401'
        ),
        { status: 401 }
      ),
    };
  }
  const resolvedUser = resolveMockUserForCapabilities(session.baseUser);
  if (!canRetrySync('Cloud', resolvedUser)) {
    return {
      ok: false,
      response: HttpResponse.json(
        createMockErrorEnvelope(
          'FORBIDDEN',
          'Cloud Org Admin with sync:retry scope is required.',
          'mock-trace-sync-admin-403'
        ),
        { status: 403 }
      ),
    };
  }
  return {
    ok: true,
    userId: session.baseUser.user_id,
    organizationId: session.baseUser.organization_id,
  };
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
      credential_expires_at: localNodeState.is_enrolled
        ? localNodeState.credential_expires_at
        : null,
      auth_failed: localNodeState.is_enrolled
        ? localNodeState.auth_failed
        : false,
      last_sync_error_code: localNodeState.is_enrolled
        ? localNodeState.last_sync_error_code
        : null,
      last_sync_error_message: localNodeState.is_enrolled
        ? localNodeState.last_sync_error_message
        : null,
      parked_outbox_count: localNodeState.is_enrolled
        ? localNodeState.parked_outbox_count
        : 0,
      conflict_halted: localNodeState.is_enrolled
        ? localNodeState.conflict_halted
        : false,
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

  // POST /api/v1/local-node/reauthorize (Admin + enrolled branch)
  http.post('*/api/v1/local-node/reauthorize', async ({ request }) => {
    if (!isBranchLocalRequest(request)) {
      return branchLocalOnlyNotFound('/api/v1/local-node/reauthorize');
    }

    const session = readMockAuthSession();
    if (
      !session ||
      request.headers.get('Authorization') !== 'Bearer ' + session.access_token
    ) {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'UNAUTHORIZED',
          'Authentication is required to re-authorize this terminal.',
          'mock-reauthorize-401'
        ),
        { status: 401 }
      );
    }

    if (
      session.baseUser.role !== 'Admin' ||
      session.baseUser.organization_id !== localNodeState.organization_id
    ) {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'FORBIDDEN',
          'Admin role is required to re-authorize this terminal.',
          'mock-reauthorize-403'
        ),
        { status: 403 }
      );
    }

    if (
      !localNodeState.is_enrolled ||
      !isAllowedBranch(
        resolveMockUserForCapabilities(session.baseUser),
        localNodeState.branch_id
      )
    ) {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'FORBIDDEN_BRANCH',
          'No access to enrolled branch.',
          'mock-reauthorize-branch'
        ),
        { status: 403 }
      );
    }

    if (localNodeState.staticEnrollment) {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'CONFLICT',
          'Static enrollment tokens cannot be rotated via reauthorize.',
          'mock-reauthorize-static-409'
        ),
        { status: 409 }
      );
    }

    const body: unknown = await request.json().catch(() => null);
    if (!isPlainRecord(body)) {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'MALFORMED_REQUEST',
          'Re-authorization request body must be a JSON object.',
          'mock-reauthorize-400'
        ),
        { status: 400 }
      );
    }

    const rawToken = typeof body.token === 'string' ? body.token.trim() : '';
    const details: NormalizedApiErrorDetail[] = [];
    if (!rawToken) {
      details.push({
        field: 'token',
        issue: 'Activation code is required.',
      });
    }
    if (typeof body.cloud_base_url === 'string' && body.cloud_base_url.trim()) {
      const normalized = body.cloud_base_url.trim().replace(/\/+$/, '');
      if (normalized !== localNodeState.cloud_base_url.replace(/\/+$/, '')) {
        details.push({
          field: 'cloud_base_url',
          issue:
            'Server address must match the pinned Central Office address for this terminal.',
        });
      }
    }
    if (details.length > 0) {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'VALIDATION_ERROR',
          'Re-authorization request failed validation.',
          'mock-reauthorize-422',
          details
        ),
        { status: 422 }
      );
    }

    if (rawToken === 'wrong-branch-token') {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'CONFLICT',
          'This activation code belongs to a different pharmacy branch.',
          'mock-reauthorize-wrong-branch-409'
        ),
        { status: 409 }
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
          'Activation code is invalid, expired, or has already been redeemed.',
          'mock-reauthorize-token-401'
        ),
        { status: 401 }
      );
    }

    const nowIso = new Date().toISOString();
    const credentialExpiresAt = new Date(
      Date.now() + 30 * 24 * 60 * 60 * 1000
    ).toISOString();
    redeemedTokens.push(rawToken);
    localNodeState = {
      ...localNodeState,
      credential_expires_at: credentialExpiresAt,
      auth_failed: false,
      last_sync_error_code: null,
      last_sync_error_message: null,
    };

    const response: ReauthorizeLocalNodeResponse = {
      organization_id: localNodeState.organization_id,
      branch_id: localNodeState.branch_id,
      branch_code: localNodeState.branch_code,
      branch_name: localNodeState.branch_name,
      cloud_base_url: localNodeState.cloud_base_url,
      issued_at: nowIso,
      credential_expires_at: credentialExpiresAt,
      auth_cleared: true,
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
      localNodeState.auth_failed ||
      localNodeState.conflict_halted ||
      localNodeState.had_transient_failure;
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
      auth_failed: localNodeState.auth_failed,
      last_sync_error_code: localNodeState.last_sync_error_code,
      last_sync_error_message: localNodeState.last_sync_error_message,
      parked_outbox_count: localNodeState.parked_outbox_count,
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
    if (localNodeState.auth_failed)
      return HttpResponse.json(
        createMockErrorEnvelope(
          'CONFLICT',
          'Terminal sync authorization has expired. Re-authorize this terminal before resetting.',
          'mock-reset-auth-failed',
          [
            {
              field: 'auth_failed',
              issue:
                'Sync credentials expired or were revoked. Re-authorize the terminal first.',
            },
          ]
        ),
        { status: 409 }
      );
    if (localNodeState.parked_outbox_count > 0)
      return HttpResponse.json(
        createMockErrorEnvelope(
          'CONFLICT',
          'Parked updates remain unresolved in Central Office.',
          'mock-reset-parked',
          [
            {
              field: 'parked_outbox_count',
              issue:
                localNodeState.parked_outbox_count +
                ' parked update(s) must be resolved in Central Office before resetting.',
            },
          ]
        ),
        { status: 409 }
      );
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
      parked_outbox_count: 0,
      auth_failed: false,
      last_sync_error_code: null,
      last_sync_error_message: null,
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

  // GET /api/v1/sync/conflicts (Cloud Org Admin + sync:retry)
  http.get('*/api/v1/sync/conflicts', ({ request }) => {
    const auth = ensureCloudSyncAdmin(request);
    if (!auth.ok) return auth.response;

    const url = new URL(request.url);
    const branchId = url.searchParams.get('branch_id')?.trim() ?? '';
    const statusParam = (url.searchParams.get('status') ??
      'CONFLICT') as SyncConflictStatusFilter;
    const page = Math.max(
      1,
      Number.parseInt(url.searchParams.get('page') ?? '1', 10) || 1
    );
    const pageSize = Math.min(
      200,
      Math.max(
        1,
        Number.parseInt(url.searchParams.get('page_size') ?? '20', 10) || 20
      )
    );

    const filtered = mockSyncConflicts.filter((item) => {
      if (branchId && item.branch_id !== branchId) return false;
      if (statusParam === 'ALL') return true;
      return item.processing_status === statusParam;
    });
    const start = (page - 1) * pageSize;
    return HttpResponse.json(
      {
        items: filtered.slice(start, start + pageSize),
        page,
        page_size: pageSize,
        total_count: filtered.length,
        next_cursor: null,
      },
      { status: 200 }
    );
  }),

  // POST /api/v1/sync/operations/:operationId/retry (Cloud Org Admin + sync:retry)
  http.post(
    '*/api/v1/sync/operations/:operationId/retry',
    async ({ params, request }) => {
      const auth = ensureCloudSyncAdmin(request);
      if (!auth.ok) return auth.response;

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

      const targetIndex = mockSyncConflicts.findIndex(
        (item) => item.operation_id === operationId
      );
      const target =
        targetIndex >= 0 ? mockSyncConflicts[targetIndex] : undefined;
      if (target) {
        if (
          target.processing_status !== 'CONFLICT' &&
          target.processing_status !== 'PARKED'
        ) {
          return HttpResponse.json(
            createMockErrorEnvelope(
              'INVALID_STATE_TRANSITION',
              'Only head-of-line conflicted or parked operations can be retried.',
              'mock-trace-sync-retry-409'
            ),
            { status: 409 }
          );
        }
        mockSyncConflicts[targetIndex] = {
          ...target,
          processing_status: 'APPLIED',
          result_code: 'APPLIED',
          is_head_of_line: false,
          last_error_code: null,
          last_error_message: null,
        };
      }
      const seq = target?.branch_sequence ?? 42;
      const result: SyncOperationResultDto = {
        operation_id: operationId,
        branch_sequence: seq,
        status: 'APPLIED',
        expected_next_sequence: seq + 1,
        conflict_code: null,
        message: 'Conflicted operation reprocessed and applied successfully.',
        details: [],
      };
      return HttpResponse.json(result, { status: 200 });
    }
  ),

  // POST /api/v1/sync/operations/:operationId/park (Cloud Org Admin + sync:retry)
  http.post(
    '*/api/v1/sync/operations/:operationId/park',
    async ({ params, request }) => {
      const auth = ensureCloudSyncAdmin(request);
      if (!auth.ok) return auth.response;

      const operationId = String(params.operationId ?? '').trim();
      const body: unknown = await request.json().catch(() => null);
      const reason =
        isPlainRecord(body) && typeof body.reason === 'string'
          ? body.reason.trim()
          : '';
      const allowOpaquePark =
        isPlainRecord(body) && body.allow_opaque_park === true;

      if (reason.length < 3 || reason.length > 500) {
        return HttpResponse.json(
          createMockErrorEnvelope(
            'VALIDATION_ERROR',
            'Park reason must be between 3 and 500 characters.',
            'mock-trace-sync-park-422',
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

      const targetIndex = mockSyncConflicts.findIndex(
        (item) => item.operation_id === operationId
      );
      if (targetIndex < 0) {
        return HttpResponse.json(
          createMockErrorEnvelope(
            'NOT_FOUND',
            'Sync operation not found.',
            'mock-trace-sync-park-404'
          ),
          { status: 404 }
        );
      }

      const target = mockSyncConflicts[targetIndex];
      const isParkable =
        (target.processing_status === 'CONFLICT' ||
          target.processing_status === 'FAILED') &&
        target.is_head_of_line;
      if (!isParkable) {
        return HttpResponse.json(
          createMockErrorEnvelope(
            'INVALID_STATE_TRANSITION',
            'Only a head-of-line conflicted or failed operation can be parked.',
            'mock-trace-sync-park-409'
          ),
          { status: 409 }
        );
      }

      const isOpaque = target.document_summary.is_payload_corrupt;
      if (isOpaque && !allowOpaquePark) {
        return HttpResponse.json(
          createMockErrorEnvelope(
            'VALIDATION_ERROR',
            'This operation has an opaque payload. Confirm allow_opaque_park to park it.',
            'mock-trace-sync-park-opaque-422',
            [
              {
                field: 'allow_opaque_park',
                issue:
                  'Explicit confirmation is required to park an opaque or unreadable payload.',
              },
            ]
          ),
          { status: 422 }
        );
      }

      const nowIso = new Date().toISOString();
      mockSyncConflicts[targetIndex] = {
        ...target,
        processing_status: 'PARKED',
        is_head_of_line: false,
      };
      const response: NormalizedSyncParkOperationResponse = {
        operation_id: target.operation_id,
        branch_id: target.branch_id,
        branch_sequence: target.branch_sequence,
        processing_status: 'PARKED',
        result_code: target.result_code,
        new_last_applied_sequence: target.branch_sequence,
        parked_at: nowIso,
        auto_parked: false,
        is_dependency_opaque: isOpaque,
        dependency_keys: [],
      };
      return HttpResponse.json(response, { status: 200 });
    }
  ),

  // POST /api/v1/sync/operations/:operationId/discard (Cloud Org Admin + sync:retry)
  http.post(
    '*/api/v1/sync/operations/:operationId/discard',
    async ({ params, request }) => {
      const auth = ensureCloudSyncAdmin(request);
      if (!auth.ok) return auth.response;

      const operationId = String(params.operationId ?? '').trim();
      const body: unknown = await request.json().catch(() => null);
      const reasonCode =
        isPlainRecord(body) && typeof body.reason_code === 'string'
          ? body.reason_code.trim()
          : '';
      const reason =
        isPlainRecord(body) && typeof body.reason === 'string'
          ? body.reason.trim()
          : '';
      const requiresReconciliation =
        isPlainRecord(body) && typeof body.requires_reconciliation === 'boolean'
          ? body.requires_reconciliation
          : true;

      const errors: NormalizedApiErrorDetail[] = [];
      if (!reasonCode || reasonCode.length > 100) {
        errors.push({
          field: 'reason_code',
          issue: 'Reason code must be between 1 and 100 characters.',
        });
      }
      if (reason.length < 3 || reason.length > 500) {
        errors.push({
          field: 'reason',
          issue: 'Reason must be between 3 and 500 characters.',
        });
      }
      if (errors.length > 0) {
        return HttpResponse.json(
          createMockErrorEnvelope(
            'VALIDATION_ERROR',
            'Discard request failed validation.',
            'mock-trace-sync-discard-422',
            errors
          ),
          { status: 422 }
        );
      }

      const targetIndex = mockSyncConflicts.findIndex(
        (item) => item.operation_id === operationId
      );
      if (targetIndex < 0) {
        return HttpResponse.json(
          createMockErrorEnvelope(
            'NOT_FOUND',
            'Sync operation not found.',
            'mock-trace-sync-discard-404'
          ),
          { status: 404 }
        );
      }
      const target = mockSyncConflicts[targetIndex];
      const canDiscard =
        target.processing_status === 'PARKED' ||
        ((target.processing_status === 'CONFLICT' ||
          target.processing_status === 'FAILED') &&
          target.is_head_of_line);
      if (!canDiscard) {
        return HttpResponse.json(
          createMockErrorEnvelope(
            'INVALID_STATE_TRANSITION',
            'Only a head-of-line conflicted/failed operation or a parked operation can be discarded.',
            'mock-trace-sync-discard-409'
          ),
          { status: 409 }
        );
      }

      const recStatus: SyncReconciliationStatus = requiresReconciliation
        ? 'PENDING_REVIEW'
        : 'RESOLVED_NO_ACTION';
      const reconciliationId = `rec-${target.operation_id}`;
      const nowIso = new Date().toISOString();

      mockSyncConflicts[targetIndex] = {
        ...target,
        processing_status: 'DISCARDED',
        is_head_of_line: false,
        reconciliation_status: recStatus,
      };
      mockSyncReconciliations.unshift({
        reconciliation_id: reconciliationId,
        organization_id: auth.organizationId,
        branch_id: target.branch_id,
        branch_code: target.branch_code,
        branch_name: target.branch_name,
        operation_id: target.operation_id,
        branch_sequence: target.branch_sequence,
        operation_type: target.operation_type,
        discarded_by_user_id: auth.userId,
        discarded_at: nowIso,
        discard_reason_code: reasonCode,
        discard_reason_note: reason,
        reconciliation_status: recStatus,
        resolution_note: requiresReconciliation ? null : reason,
        resolved_by_user_id: requiresReconciliation ? null : auth.userId,
        resolved_at: requiresReconciliation ? null : nowIso,
        extracted_summary_json: JSON.stringify({
          operation_type: target.operation_type,
          ...target.document_summary,
        }),
      });

      const response: NormalizedSyncDiscardOperationResponse = {
        operation_id: target.operation_id,
        branch_id: target.branch_id,
        branch_sequence: target.branch_sequence,
        processing_status: 'DISCARDED',
        result_code: target.result_code,
        new_last_applied_sequence: target.branch_sequence,
        reconciliation_id: reconciliationId,
        reconciliation_status: recStatus,
      };
      return HttpResponse.json(response, { status: 200 });
    }
  ),

  // GET /api/v1/sync/reconciliations (Cloud Org Admin + sync:retry)
  http.get('*/api/v1/sync/reconciliations', ({ request }) => {
    const auth = ensureCloudSyncAdmin(request);
    if (!auth.ok) return auth.response;

    const url = new URL(request.url);
    const branchId = url.searchParams.get('branch_id')?.trim() ?? '';
    const statusParam = url.searchParams.get('status')?.trim() ?? '';
    const page = Math.max(
      1,
      Number.parseInt(url.searchParams.get('page') ?? '1', 10) || 1
    );
    const pageSize = Math.min(
      200,
      Math.max(
        1,
        Number.parseInt(url.searchParams.get('page_size') ?? '20', 10) || 20
      )
    );

    const filtered = mockSyncReconciliations.filter((item) => {
      if (branchId && item.branch_id !== branchId) return false;
      if (statusParam && item.reconciliation_status !== statusParam)
        return false;
      return true;
    });
    const start = (page - 1) * pageSize;
    return HttpResponse.json(
      {
        items: filtered.slice(start, start + pageSize),
        page,
        page_size: pageSize,
        total_count: filtered.length,
        next_cursor: null,
      },
      { status: 200 }
    );
  }),

  // POST /api/v1/sync/reconciliations/:reconciliationId/resolve (Cloud Org Admin + sync:retry)
  http.post(
    '*/api/v1/sync/reconciliations/:reconciliationId/resolve',
    async ({ params, request }) => {
      const auth = ensureCloudSyncAdmin(request);
      if (!auth.ok) return auth.response;

      const reconciliationId = String(params.reconciliationId ?? '').trim();
      const body: unknown = await request.json().catch(() => null);
      const status =
        isPlainRecord(body) && typeof body.status === 'string'
          ? body.status.trim()
          : '';
      const isResolvedStatus = (
        value: string
      ): value is Exclude<SyncReconciliationStatus, 'PENDING_REVIEW'> =>
        value === 'RESOLVED_ADJUSTED' || value === 'RESOLVED_NO_ACTION';
      const note =
        isPlainRecord(body) && typeof body.note === 'string'
          ? body.note.trim()
          : '';

      const errors: NormalizedApiErrorDetail[] = [];
      if (!isResolvedStatus(status)) {
        errors.push({
          field: 'status',
          issue: 'Status must be RESOLVED_ADJUSTED or RESOLVED_NO_ACTION.',
        });
      }
      if (note.length < 3 || note.length > 500) {
        errors.push({
          field: 'note',
          issue: 'Note must be between 3 and 500 characters.',
        });
      }
      if (errors.length > 0 || !isResolvedStatus(status)) {
        return HttpResponse.json(
          createMockErrorEnvelope(
            'VALIDATION_ERROR',
            'Reconciliation resolution failed validation.',
            'mock-trace-sync-resolve-422',
            errors
          ),
          { status: 422 }
        );
      }

      const targetIndex = mockSyncReconciliations.findIndex(
        (item) => item.reconciliation_id === reconciliationId
      );
      if (targetIndex < 0) {
        return HttpResponse.json(
          createMockErrorEnvelope(
            'NOT_FOUND',
            'Reconciliation record not found.',
            'mock-trace-sync-resolve-404'
          ),
          { status: 404 }
        );
      }
      const target = mockSyncReconciliations[targetIndex];
      if (target.reconciliation_status !== 'PENDING_REVIEW') {
        return HttpResponse.json(
          createMockErrorEnvelope(
            'INVALID_STATE_TRANSITION',
            'Only pending reconciliation items can be resolved.',
            'mock-trace-sync-resolve-409'
          ),
          { status: 409 }
        );
      }

      const updated: NormalizedSyncConflictReconciliation = {
        ...target,
        reconciliation_status: status,
        resolution_note: note,
        resolved_by_user_id: auth.userId,
        resolved_at: new Date().toISOString(),
      };
      mockSyncReconciliations[targetIndex] = updated;
      const conflictIdx = mockSyncConflicts.findIndex(
        (item) => item.operation_id === target.operation_id
      );
      if (conflictIdx >= 0) {
        mockSyncConflicts[conflictIdx] = {
          ...mockSyncConflicts[conflictIdx],
          reconciliation_status: status,
        };
      }
      return HttpResponse.json(updated, { status: 200 });
    }
  ),
];
