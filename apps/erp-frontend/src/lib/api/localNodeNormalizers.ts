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

import { z } from 'zod';
import type {
  ActivateLocalNodeResult,
  LocalNodeResetResult,
  LocalNodeStatus,
  LocalNodeSyncNowResult,
  NormalizedActivateLocalNodeResult,
  NormalizedApiErrorDetail,
  NormalizedLocalNodeResetResult,
  NormalizedLocalNodeStatus,
  NormalizedLocalNodeSyncNowResult,
  SyncDeliveryOutcome,
  SyncOperationResultDto,
} from '../../types/api';
import {
  ContractValidationError,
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

const timestamp = z.string().datetime({ offset: true });
function checkedTimestamp(
  value: string,
  field: string,
  endpoint?: string
): string {
  if (
    !timestamp.safeParse(value).success ||
    !Number.isFinite(Date.parse(value))
  )
    throw new ContractValidationError(
      formatValidationMessage(
        field,
        'expected a date-time with offset',
        endpoint
      ),
      endpoint
    );
  return value;
}

function requireNonNegativeInteger(
  record: Record<string, unknown>,
  field: string,
  endpoint?: string
): number {
  const value = requireInteger(record, field, endpoint);
  if (value < 0 || value > 2_147_483_647) {
    throw new ContractValidationError(
      formatValidationMessage(field, 'must be a non-negative int32', endpoint),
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
    runtime_mode: requireEnum(
      raw,
      'runtime_mode',
      (mode): mode is 'BranchLocal' => mode === 'BranchLocal',
      endpoint
    ),
    is_enrolled: requireBoolean(raw, 'is_enrolled', endpoint),
    organization_id: requireNullableString(raw, 'organization_id', endpoint),
    branch_id: requireNullableString(raw, 'branch_id', endpoint),
    branch_code: requireNullableString(raw, 'branch_code', endpoint),
    branch_name: requireNullableString(raw, 'branch_name', endpoint),
    cloud_base_url: requireNullableString(raw, 'cloud_base_url', endpoint),
    last_bootstrap_at:
      raw.last_bootstrap_at === null
        ? null
        : checkedTimestamp(
            requireString(raw, 'last_bootstrap_at', endpoint),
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
    credential_expires_at: checkedTimestamp(
      requireString(raw, 'credential_expires_at', endpoint),
      'credential_expires_at',
      endpoint
    ),
    bootstrap_applied: requireBoolean(raw, 'bootstrap_applied', endpoint),
    synced_at: checkedTimestamp(
      requireString(raw, 'synced_at', endpoint),
      'synced_at',
      endpoint
    ),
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
    inventory_batches_synced: requireNonNegativeInteger(
      raw,
      'inventory_batches_synced',
      endpoint
    ),
    stock_balances_synced: requireNonNegativeInteger(
      raw,
      'stock_balances_synced',
      endpoint
    ),
    sales_orders_synced: requireNonNegativeInteger(
      raw,
      'sales_orders_synced',
      endpoint
    ),
    sales_invoices_synced: requireNonNegativeInteger(
      raw,
      'sales_invoices_synced',
      endpoint
    ),
    sales_payments_synced: requireNonNegativeInteger(
      raw,
      'sales_payments_synced',
      endpoint
    ),
    sales_returns_synced: requireNonNegativeInteger(
      raw,
      'sales_returns_synced',
      endpoint
    ),
    sales_refunds_synced: requireNonNegativeInteger(
      raw,
      'sales_refunds_synced',
      endpoint
    ),
    inventory_txns_synced: requireNonNegativeInteger(
      raw,
      'inventory_txns_synced',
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
    synced_operations_count: requireNonNegativeInteger(
      raw,
      'synced_operations_count',
      endpoint
    ),
    local_data_cleared: requireBoolean(raw, 'local_data_cleared', endpoint),
    reset: requireBoolean(raw, 'reset', endpoint),
    is_enrolled: requireBoolean(raw, 'is_enrolled', endpoint),
    message: requireString(raw, 'message', endpoint),
  };
}

export const SYNC_DELIVERY_OUTCOMES = [
  'APPLIED',
  'ALREADY_APPLIED',
  'CONFLICT',
  'FAILED',
] as const satisfies readonly SyncDeliveryOutcome[];

export function isSyncDeliveryOutcome(
  value: unknown
): value is SyncDeliveryOutcome {
  return (
    typeof value === 'string' &&
    SYNC_DELIVERY_OUTCOMES.some((outcome) => outcome === value)
  );
}

/**
 * Validates and normalizes a `SyncOperationResultDto`
 * (`POST /sync/operations/{operationId}/retry`).
 */
export function normalizeSyncOperationResult(
  raw: unknown,
  endpoint?: string
): SyncOperationResultDto {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'SyncOperationResultDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  const operation_id = requireString(raw, 'operation_id', endpoint);
  const branch_sequence = requireInteger(raw, 'branch_sequence', endpoint);
  const status = requireEnum(raw, 'status', isSyncDeliveryOutcome, endpoint);

  let expected_next_sequence: number | null = null;
  if (
    raw.expected_next_sequence !== undefined &&
    raw.expected_next_sequence !== null
  ) {
    if (
      typeof raw.expected_next_sequence !== 'number' ||
      !Number.isInteger(raw.expected_next_sequence)
    ) {
      throw new ContractValidationError(
        formatValidationMessage(
          'expected_next_sequence',
          'must be an integer or null',
          endpoint
        ),
        endpoint
      );
    }
    expected_next_sequence = raw.expected_next_sequence;
  }

  const details: NormalizedApiErrorDetail[] = [];
  if (raw.details !== undefined && raw.details !== null) {
    if (!Array.isArray(raw.details)) {
      throw new ContractValidationError(
        formatValidationMessage('details', 'must be an array', endpoint),
        endpoint
      );
    }
    for (const item of raw.details) {
      if (
        !isPlainRecord(item) ||
        typeof item.field !== 'string' ||
        typeof item.issue !== 'string'
      ) {
        throw new ContractValidationError(
          formatValidationMessage(
            'details[]',
            'must contain { field, issue } strings',
            endpoint
          ),
          endpoint
        );
      }
      details.push({ field: item.field, issue: item.issue });
    }
  }

  return {
    operation_id,
    branch_sequence,
    status,
    expected_next_sequence,
    conflict_code: requireNullableString(raw, 'conflict_code', endpoint, {
      allowUndefined: true,
    }),
    message: requireNullableString(raw, 'message', endpoint, {
      allowUndefined: true,
    }),
    details,
  };
}
