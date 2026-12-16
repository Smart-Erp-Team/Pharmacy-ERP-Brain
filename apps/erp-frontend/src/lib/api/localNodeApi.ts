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
} from '../../types/api';
import { apiClient, toInvalidResponseError } from './client';
import {
  normalizeActivateLocalNodeResponse,
  normalizeLocalNodeResetResponse,
  normalizeLocalNodeStatus,
  normalizeLocalNodeSyncNowResponse,
} from './localNodeNormalizers';
import { ContractValidationError } from './normalizers';

const LOCAL_NODE_STATUS_ENDPOINT = '/local-node/status';
const LOCAL_NODE_ACTIVATE_ENDPOINT = '/local-node/activate';
const LOCAL_NODE_SYNC_NOW_ENDPOINT = '/local-node/sync-now';
const LOCAL_NODE_RESET_ENDPOINT = '/local-node/reset';

function wrapContractError(error: unknown, status?: number): never {
  if (error instanceof ContractValidationError) {
    throw toInvalidResponseError(error, status);
  }
  throw error;
}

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

  try {
    return normalizeLocalNodeStatus(response.data, LOCAL_NODE_STATUS_ENDPOINT);
  } catch (error: unknown) {
    wrapContractError(error, response.status);
  }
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

  try {
    return normalizeActivateLocalNodeResponse(
      response.data,
      LOCAL_NODE_ACTIVATE_ENDPOINT
    );
  } catch (error: unknown) {
    wrapContractError(error, response.status);
  }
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

  try {
    return normalizeLocalNodeSyncNowResponse(
      response.data,
      LOCAL_NODE_SYNC_NOW_ENDPOINT
    );
  } catch (error: unknown) {
    wrapContractError(error, response.status);
  }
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

  try {
    return normalizeLocalNodeResetResponse(
      response.data,
      LOCAL_NODE_RESET_ENDPOINT
    );
  } catch (error: unknown) {
    wrapContractError(error, response.status);
  }
}
