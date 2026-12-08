/**
 * Pharmacy ERP — BranchLocal Node Runtime Contract Normalizers
 *
 * Validates and normalizes BranchLocal node status, activation, sync-now,
 * and reset payloads against `/contracts/openapi.erp.yaml`.
 *
 * Architectural invariant:
 *  - Imports primitive guards & shared helpers from `./normalizers`.
 *  - NEVER imports `client.ts` (zero circular imports).
 */

import type {
  ActivateLocalNodeResult,
  LocalNodeResetResult,
  LocalNodeStatus,
  LocalNodeSyncNowResult,
  NormalizedActivateLocalNodeResult,
  NormalizedLocalNodeResetResult,
  NormalizedLocalNodeStatus,
  NormalizedLocalNodeSyncNowResult,
} from '../../types/api';
import {
  ContractValidationError,
  isErpRuntimeMode,
  isPlainRecord,
  requireBoolean,
  requireEnum,
  requireInteger,
  requireNullableString,
  requireString,
} from './normalizers';

export type {
  ActivateLocalNodeResult,
  LocalNodeResetResult,
  LocalNodeStatus,
  LocalNodeSyncNowResult,
  NormalizedActivateLocalNodeResult,
  NormalizedLocalNodeResetResult,
  NormalizedLocalNodeStatus,
  NormalizedLocalNodeSyncNowResult,
};

function formatValidationMessage(
  fieldPath: string,
  reason: string,
  endpoint?: string
): string {
  const prefix = endpoint ? `${endpoint}: ` : '';
  return `${prefix}Expected valid "${fieldPath}" (${reason}).`;
}

function requireNonNegativeInteger(
  record: Record<string, unknown>,
  field: string,
  endpoint?: string
): number {
  const value = requireInteger(record, field, endpoint);
  if (value < 0) {
    throw new ContractValidationError(
      formatValidationMessage(
        field,
        'must be a non-negative integer',
        endpoint
      ),
      endpoint
    );
  }
  return value;
}

/**
 * Validates and normalizes a `LocalNodeStatusDto` (`GET /local-node/status`).
 */
export function normalizeLocalNodeStatus(
  raw: unknown,
  endpoint?: string
): LocalNodeStatus {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'LocalNodeStatusDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    runtime_mode: requireEnum(raw, 'runtime_mode', isErpRuntimeMode, endpoint),
    is_enrolled: requireBoolean(raw, 'is_enrolled', endpoint),
    organization_id: requireNullableString(raw, 'organization_id', endpoint),
    branch_id: requireNullableString(raw, 'branch_id', endpoint),
    branch_code: requireNullableString(raw, 'branch_code', endpoint),
    branch_name: requireNullableString(raw, 'branch_name', endpoint),
    cloud_base_url: requireNullableString(raw, 'cloud_base_url', endpoint),
    last_bootstrap_at: requireNullableString(
      raw,
      'last_bootstrap_at',
      endpoint
    ),
    pending_outbox_count: requireNonNegativeInteger(
      raw,
      'pending_outbox_count',
      endpoint
    ),
  };
}

/**
 * Validates and normalizes an `ActivateLocalNodeResponse`
 * (`POST /local-node/activate`).
 */
export function normalizeActivateLocalNodeResponse(
  raw: unknown,
  endpoint?: string
): ActivateLocalNodeResult {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'ActivateLocalNodeResponse',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    organization_id: requireString(raw, 'organization_id', endpoint),
    organization_code: requireString(raw, 'organization_code', endpoint),
    branch_id: requireString(raw, 'branch_id', endpoint),
    branch_code: requireString(raw, 'branch_code', endpoint),
    branch_name: requireString(raw, 'branch_name', endpoint),
    cloud_base_url: requireString(raw, 'cloud_base_url', endpoint),
    credential_expires_at: requireString(
      raw,
      'credential_expires_at',
      endpoint
    ),
    bootstrap_applied: requireBoolean(raw, 'bootstrap_applied', endpoint),
    synced_at: requireString(raw, 'synced_at', endpoint),
    employees_synced: requireNonNegativeInteger(
      raw,
      'employees_synced',
      endpoint
    ),
    users_synced: requireNonNegativeInteger(raw, 'users_synced', endpoint),
    categories_synced: requireNonNegativeInteger(
      raw,
      'categories_synced',
      endpoint
    ),
    products_synced: requireNonNegativeInteger(
      raw,
      'products_synced',
      endpoint
    ),
    product_uoms_synced: requireNonNegativeInteger(
      raw,
      'product_uoms_synced',
      endpoint
    ),
    locations_synced: requireNonNegativeInteger(
      raw,
      'locations_synced',
      endpoint
    ),
    reorder_rules_synced: requireNonNegativeInteger(
      raw,
      'reorder_rules_synced',
      endpoint
    ),
  };
}

/**
 * Validates and normalizes a `LocalNodeSyncNowResponse`
 * (`POST /local-node/sync-now`).
 */
export function normalizeLocalNodeSyncNowResponse(
  raw: unknown,
  endpoint?: string
): LocalNodeSyncNowResult {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'LocalNodeSyncNowResponse',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    executed: requireBoolean(raw, 'executed', endpoint),
    synced_operations_count: requireNonNegativeInteger(
      raw,
      'synced_operations_count',
      endpoint
    ),
    conflict_halted: requireBoolean(raw, 'conflict_halted', endpoint),
    pull_pages_applied: requireNonNegativeInteger(
      raw,
      'pull_pages_applied',
      endpoint
    ),
    bootstrap_applied: requireBoolean(raw, 'bootstrap_applied', endpoint),
    had_transient_failure: requireBoolean(
      raw,
      'had_transient_failure',
      endpoint
    ),
    pending_outbox_count: requireNonNegativeInteger(
      raw,
      'pending_outbox_count',
      endpoint
    ),
  };
}

/**
 * Validates and normalizes a `LocalNodeResetResponse`
 * (`POST /local-node/reset`).
 */
export function normalizeLocalNodeResetResponse(
  raw: unknown,
  endpoint?: string
): LocalNodeResetResult {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'LocalNodeResetResponse',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    reset: requireBoolean(raw, 'reset', endpoint),
    is_enrolled: requireBoolean(raw, 'is_enrolled', endpoint),
    message: requireString(raw, 'message', endpoint),
  };
}
