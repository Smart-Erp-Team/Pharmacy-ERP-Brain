/**
 * Pharmacy ERP — BranchLocal Node API Functions
 *
 * Pure async transport functions (zero React) calling the BranchLocal node
 * management endpoints via the single shared `apiClient`.
 */

import type {
  ActivateLocalNodeRequest,
  ActivateLocalNodeResult,
  DiscardSyncOperationRequest,
  ListSyncConflictsQueryParams,
  ListSyncReconciliationsQueryParams,
  LocalNodeResetResult,
  LocalNodeStatus,
  LocalNodeSyncNowResult,
  NormalizedSyncConflictItem,
  NormalizedSyncConflictReconciliation,
  NormalizedSyncDiscardOperationResponse,
  NormalizedSyncParkOperationResponse,
  PagedResult,
  ParkSyncOperationRequest,
  ReauthorizeLocalNodeRequest,
  ReauthorizeLocalNodeResult,
  ResolveSyncReconciliationRequest,
  RetrySyncOperationRequest,
  SyncOperationResultDto,
} from '../../types/api';
import { apiClient, normalizeContractResponse } from './client';
import {
  buildMutationConfig,
  type MutationRequestOptions,
} from './idempotency';
import {
  normalizeActivateLocalNodeResponse,
  normalizeLocalNodeResetResponse,
  normalizeLocalNodeStatus,
  normalizeLocalNodeSyncNowResponse,
  normalizeReauthorizeLocalNodeResponse,
  normalizeSyncConflictItem,
  normalizeSyncConflictReconciliation,
  normalizeSyncDiscardOperationResponse,
  normalizeSyncOperationResult,
  normalizeSyncParkOperationResponse,
} from './localNodeNormalizers';
import { buildPaginationQueryParams, parsePagedResult } from './pagination';

const LOCAL_NODE_STATUS_ENDPOINT = '/local-node/status';
const LOCAL_NODE_ACTIVATE_ENDPOINT = '/local-node/activate';
const LOCAL_NODE_REAUTHORIZE_ENDPOINT = '/local-node/reauthorize';
const LOCAL_NODE_SYNC_NOW_ENDPOINT = '/local-node/sync-now';
const LOCAL_NODE_RESET_ENDPOINT = '/local-node/reset';

// Operational wait budgets, not server guarantees. Each Cloud call defaults
// to 30s. Allow multiple calls per cycle and local processing. Full history
// and paged pulls have no overall deadline; a timeout needs reconciliation.
const cloudCallMs = 30_000;
const syncWaitMs = 3 * cloudCallMs;
const activationWaitMs = 6 * cloudCallMs;
const resetWaitMs = 10 * syncWaitMs + cloudCallMs;

/**
 * Fetches live enrollment, branch binding, and outbox status from BranchLocal.
 */
export async function getLocalNodeStatus(): Promise<LocalNodeStatus> {
  const response = await apiClient.get<unknown>(LOCAL_NODE_STATUS_ENDPOINT);
  return normalizeContractResponse(
    normalizeLocalNodeStatus,
    response.data,
    LOCAL_NODE_STATUS_ENDPOINT,
    response.status
  );
}

/**
 * Self-enrolls a BranchLocal node using a one-time Cloud enrollment token
 * and runs the initial branch bootstrap snapshot.
 */
export async function activateLocalNode(
  payload: ActivateLocalNodeRequest
): Promise<ActivateLocalNodeResult> {
  const response = await apiClient.post<unknown>(
    LOCAL_NODE_ACTIVATE_ENDPOINT,
    payload,
    { timeout: activationWaitMs }
  );
  return normalizeContractResponse(
    normalizeActivateLocalNodeResponse,
    response.data,
    LOCAL_NODE_ACTIVATE_ENDPOINT,
    response.status
  );
}

/**
 * Re-authorizes an already enrolled BranchLocal node in place for the same
 * branch using a new single-use Cloud enrollment token without resetting local data.
 */
export async function reauthorizeLocalNode(
  payload: ReauthorizeLocalNodeRequest
): Promise<ReauthorizeLocalNodeResult> {
  const response = await apiClient.post<unknown>(
    LOCAL_NODE_REAUTHORIZE_ENDPOINT,
    payload,
    { timeout: syncWaitMs }
  );
  return normalizeContractResponse(
    normalizeReauthorizeLocalNodeResponse,
    response.data,
    LOCAL_NODE_REAUTHORIZE_ENDPOINT,
    response.status
  );
}

/**
 * Triggers an immediate BranchLocal push/pull synchronization cycle.
 */
export async function syncLocalNodeNow(): Promise<LocalNodeSyncNowResult> {
  const response = await apiClient.post<unknown>(
    LOCAL_NODE_SYNC_NOW_ENDPOINT,
    undefined,
    { timeout: syncWaitMs }
  );
  return normalizeContractResponse(
    normalizeLocalNodeSyncNowResponse,
    response.data,
    LOCAL_NODE_SYNC_NOW_ENDPOINT,
    response.status
  );
}

/**
 * Clears local data. Static enrollment may survive decommissioning.
 */
export async function resetLocalNode(): Promise<LocalNodeResetResult> {
  const response = await apiClient.post<unknown>(
    LOCAL_NODE_RESET_ENDPOINT,
    undefined,
    { timeout: resetWaitMs }
  );
  return normalizeContractResponse(
    normalizeLocalNodeResetResponse,
    response.data,
    LOCAL_NODE_RESET_ENDPOINT,
    response.status
  );
}

/**
 * Cloud-only authorized retry for a head-of-line conflicted `SYNC_INBOX` entry.
 */
export async function retrySyncOperation(
  operationId: string,
  payload: RetrySyncOperationRequest,
  options?: MutationRequestOptions
): Promise<SyncOperationResultDto> {
  const normalizedId = operationId.trim();
  const endpoint = `/sync/operations/${encodeURIComponent(normalizedId)}/retry`;
  const response = await apiClient.post<unknown>(
    endpoint,
    payload,
    buildMutationConfig(options)
  );
  return normalizeContractResponse(
    normalizeSyncOperationResult,
    response.data,
    endpoint,
    response.status
  );
}

const SYNC_CONFLICTS_ENDPOINT = '/sync/conflicts';
const SYNC_RECONCILIATIONS_ENDPOINT = '/sync/reconciliations';

/**
 * Cloud-only paged listing of conflicted, discarded, or failed `SYNC_INBOX` operations.
 */
export async function listSyncConflicts(
  params?: ListSyncConflictsQueryParams
): Promise<PagedResult<NormalizedSyncConflictItem>> {
  const query: ListSyncConflictsQueryParams = {
    ...buildPaginationQueryParams(params),
    ...(params?.branch_id?.trim()
      ? { branch_id: params.branch_id.trim() }
      : {}),
    ...(params?.status ? { status: params.status } : {}),
  };
  const response = await apiClient.get<unknown>(SYNC_CONFLICTS_ENDPOINT, {
    params: query,
  });
  return parsePagedResult(
    response.data,
    SYNC_CONFLICTS_ENDPOINT,
    (item) => normalizeSyncConflictItem(item, SYNC_CONFLICTS_ENDPOINT),
    response.status
  );
}

/**
 * Cloud-only causal park-and-bypass for a head-of-line CONFLICT or FAILED entry.
 */
export async function parkSyncOperation(
  operationId: string,
  payload: ParkSyncOperationRequest,
  options?: MutationRequestOptions
): Promise<NormalizedSyncParkOperationResponse> {
  const normalizedId = operationId.trim();
  const endpoint = `/sync/operations/${encodeURIComponent(normalizedId)}/park`;
  const response = await apiClient.post<unknown>(
    endpoint,
    payload,
    buildMutationConfig(options)
  );
  return normalizeContractResponse(
    normalizeSyncParkOperationResponse,
    response.data,
    endpoint,
    response.status
  );
}

/**
 * Cloud-only quarantine/discard of a conflicted, failed, or parked `SYNC_INBOX` entry.
 */
export async function discardSyncOperation(
  operationId: string,
  payload: DiscardSyncOperationRequest,
  options?: MutationRequestOptions
): Promise<NormalizedSyncDiscardOperationResponse> {
  const normalizedId = operationId.trim();
  const endpoint = `/sync/operations/${encodeURIComponent(normalizedId)}/discard`;
  const response = await apiClient.post<unknown>(
    endpoint,
    payload,
    buildMutationConfig(options)
  );
  return normalizeContractResponse(
    normalizeSyncDiscardOperationResponse,
    response.data,
    endpoint,
    response.status
  );
}

/**
 * Cloud-only paged listing of post-discard sync conflict reconciliation items.
 */
export async function listSyncReconciliations(
  params?: ListSyncReconciliationsQueryParams
): Promise<PagedResult<NormalizedSyncConflictReconciliation>> {
  const query: ListSyncReconciliationsQueryParams = {
    ...buildPaginationQueryParams(params),
    ...(params?.branch_id?.trim()
      ? { branch_id: params.branch_id.trim() }
      : {}),
    ...(params?.status ? { status: params.status } : {}),
  };
  const response = await apiClient.get<unknown>(SYNC_RECONCILIATIONS_ENDPOINT, {
    params: query,
  });
  return parsePagedResult(
    response.data,
    SYNC_RECONCILIATIONS_ENDPOINT,
    (item) =>
      normalizeSyncConflictReconciliation(item, SYNC_RECONCILIATIONS_ENDPOINT),
    response.status
  );
}

/**
 * Cloud-only sign-off resolving a `PENDING_REVIEW` sync reconciliation record.
 */
export async function resolveSyncReconciliation(
  reconciliationId: string,
  payload: ResolveSyncReconciliationRequest,
  options?: MutationRequestOptions
): Promise<NormalizedSyncConflictReconciliation> {
  const normalizedId = reconciliationId.trim();
  const endpoint = `/sync/reconciliations/${encodeURIComponent(normalizedId)}/resolve`;
  const response = await apiClient.post<unknown>(
    endpoint,
    payload,
    buildMutationConfig(options)
  );
  return normalizeContractResponse(
    normalizeSyncConflictReconciliation,
    response.data,
    endpoint,
    response.status
  );
}
