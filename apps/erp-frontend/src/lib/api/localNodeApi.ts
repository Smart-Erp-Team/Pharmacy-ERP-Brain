/**
 * Pharmacy ERP — BranchLocal Node API Functions
 *
 * Pure async transport functions (zero React) calling the BranchLocal node
 * management endpoints via the single shared `apiClient`.
 */

import type {
  ActivateLocalNodeRequest,
  ActivateLocalNodeResult,
  LocalNodeResetResult,
  LocalNodeStatus,
  LocalNodeSyncNowResult,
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
  normalizeSyncOperationResult,
} from './localNodeNormalizers';

const LOCAL_NODE_STATUS_ENDPOINT = '/local-node/status';
const LOCAL_NODE_ACTIVATE_ENDPOINT = '/local-node/activate';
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
