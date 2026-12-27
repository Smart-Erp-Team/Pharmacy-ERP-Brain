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
  NormalizedReauthorizeLocalNodeResult,
  NormalizedSyncConflictItem,
  NormalizedSyncConflictReconciliation,
  NormalizedSyncDiscardOperationResponse,
  NormalizedSyncDocumentSummary,
  NormalizedSyncParkOperationResponse,
  ReauthorizeLocalNodeResult,
  SyncConflictStatusFilter,
  SyncDeliveryOutcome,
  SyncOperationReconciliationState,
  SyncOperationResultDto,
  SyncOperationType,
  SyncProcessingStatus,
  SyncReconciliationStatus,
  SyncResultCode,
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
  NormalizedReauthorizeLocalNodeResult,
  ReauthorizeLocalNodeResult,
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
    credential_expires_at:
      raw.credential_expires_at === null ||
      raw.credential_expires_at === undefined
        ? null
        : checkedTimestamp(
            requireString(raw, 'credential_expires_at', endpoint),
            'credential_expires_at',
            endpoint
          ),
    auth_failed:
      raw.auth_failed === undefined
        ? false
        : requireBoolean(raw, 'auth_failed', endpoint),
    last_sync_error_code: requireNullableString(
      raw,
      'last_sync_error_code',
      endpoint,
      { allowUndefined: true }
    ),
    last_sync_error_message: requireNullableString(
      raw,
      'last_sync_error_message',
      endpoint,
      { allowUndefined: true }
    ),
    parked_outbox_count:
      raw.parked_outbox_count === undefined
        ? 0
        : requireNonNegativeInteger(raw, 'parked_outbox_count', endpoint),
    conflict_halted:
      raw.conflict_halted === undefined
        ? false
        : requireBoolean(raw, 'conflict_halted', endpoint),
  };
}

/**
 * Validates and normalizes a `ReauthorizeLocalNodeResponse`
 * (`POST /local-node/reauthorize`).
 */
export function normalizeReauthorizeLocalNodeResponse(
  raw: unknown,
  endpoint?: string
): ReauthorizeLocalNodeResult {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'ReauthorizeLocalNodeResponse',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    organization_id: requireString(raw, 'organization_id', endpoint),
    branch_id: requireString(raw, 'branch_id', endpoint),
    branch_code: requireNullableString(raw, 'branch_code', endpoint, {
      allowUndefined: true,
    }),
    branch_name: requireNullableString(raw, 'branch_name', endpoint, {
      allowUndefined: true,
    }),
    cloud_base_url: requireString(raw, 'cloud_base_url', endpoint),
    issued_at: checkedTimestamp(
      requireString(raw, 'issued_at', endpoint),
      'issued_at',
      endpoint
    ),
    credential_expires_at: checkedTimestamp(
      requireString(raw, 'credential_expires_at', endpoint),
      'credential_expires_at',
      endpoint
    ),
    auth_cleared: requireBoolean(raw, 'auth_cleared', endpoint),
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
    auth_failed:
      raw.auth_failed === undefined
        ? false
        : requireBoolean(raw, 'auth_failed', endpoint),
    last_sync_error_code: requireNullableString(
      raw,
      'last_sync_error_code',
      endpoint,
      { allowUndefined: true }
    ),
    last_sync_error_message: requireNullableString(
      raw,
      'last_sync_error_message',
      endpoint,
      { allowUndefined: true }
    ),
    parked_outbox_count:
      raw.parked_outbox_count === undefined
        ? 0
        : requireNonNegativeInteger(raw, 'parked_outbox_count', endpoint),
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
  'DISCARDED',
  'PARKED',
] as const satisfies readonly SyncDeliveryOutcome[];

export const SYNC_PROCESSING_STATUSES = [
  'RECEIVED',
  'APPLIED',
  'CONFLICT',
  'FAILED',
  'DISCARDED',
  'PARKED',
] as const satisfies readonly SyncProcessingStatus[];

export const SYNC_RESULT_CODES = [
  'APPLIED',
  'CONFLICT',
  'FAILED',
] as const satisfies readonly SyncResultCode[];

export const SYNC_CONFLICT_STATUS_FILTERS = [
  'CONFLICT',
  'PARKED',
  'DISCARDED',
  'FAILED',
  'ALL',
] as const satisfies readonly SyncConflictStatusFilter[];

export const SYNC_RECONCILIATION_STATUSES = [
  'PENDING_REVIEW',
  'RESOLVED_ADJUSTED',
  'RESOLVED_NO_ACTION',
] as const satisfies readonly SyncReconciliationStatus[];

export const SYNC_OPERATION_RECONCILIATION_STATES = [
  'NONE',
  'PENDING_REVIEW',
  'RESOLVED_ADJUSTED',
  'RESOLVED_NO_ACTION',
] as const satisfies readonly SyncOperationReconciliationState[];

export const SYNC_OPERATION_TYPES = [
  'COMPLETE_SALES_ORDER',
  'POST_SALES_RETURN',
  'POST_INVENTORY_ADJUSTMENT',
  'RECEIVE_PURCHASE_ORDER',
  'CANCEL_REMAINING_PURCHASE_ORDER',
  'POST_VENDOR_RETURN',
  'SETTLE_SALES_RETURN_REFUND',
] as const satisfies readonly SyncOperationType[];

export function isSyncProcessingStatus(
  value: unknown
): value is SyncProcessingStatus {
  return (
    typeof value === 'string' &&
    SYNC_PROCESSING_STATUSES.some((status) => status === value)
  );
}

export function isSyncResultCode(value: unknown): value is SyncResultCode {
  return (
    typeof value === 'string' &&
    SYNC_RESULT_CODES.some((code) => code === value)
  );
}

export function isSyncReconciliationStatus(
  value: unknown
): value is SyncReconciliationStatus {
  return (
    typeof value === 'string' &&
    SYNC_RECONCILIATION_STATUSES.some((status) => status === value)
  );
}

export function isSyncOperationReconciliationState(
  value: unknown
): value is SyncOperationReconciliationState {
  return (
    typeof value === 'string' &&
    SYNC_OPERATION_RECONCILIATION_STATES.some((state) => state === value)
  );
}

export function isSyncOperationType(
  value: unknown
): value is SyncOperationType {
  return (
    typeof value === 'string' &&
    SYNC_OPERATION_TYPES.some((type) => type === value)
  );
}

function requireNullableFiniteNumber(
  record: Record<string, unknown>,
  field: string,
  endpoint?: string
): number | null {
  const value = record[field];
  if (value === null || value === undefined) {
    return null;
  }
  if (typeof value !== 'number' || !Number.isFinite(value)) {
    throw new ContractValidationError(
      formatValidationMessage(
        field,
        'must be a finite number or null',
        endpoint
      ),
      endpoint
    );
  }
  return value;
}

function requireNonNegativeLong(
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

function normalizeSyncDocumentSummary(
  raw: unknown,
  endpoint?: string
): NormalizedSyncDocumentSummary {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'document_summary',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }
  return {
    document_no: requireNullableString(raw, 'document_no', endpoint, {
      allowUndefined: true,
    }),
    line_count: requireNonNegativeInteger(raw, 'line_count', endpoint),
    total_amount: requireNullableFiniteNumber(raw, 'total_amount', endpoint),
    total_quantity_base: requireNullableFiniteNumber(
      raw,
      'total_quantity_base',
      endpoint
    ),
    is_payload_corrupt: requireBoolean(raw, 'is_payload_corrupt', endpoint),
  };
}

/**
 * Validates and normalizes a `SyncConflictItemDto` from `GET /sync/conflicts`.
 */
export function normalizeSyncConflictItem(
  raw: unknown,
  endpoint?: string
): NormalizedSyncConflictItem {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'SyncConflictItemDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  let operation_type: SyncOperationType | null = null;
  if (raw.operation_type !== null && raw.operation_type !== undefined) {
    operation_type = requireEnum(
      raw,
      'operation_type',
      isSyncOperationType,
      endpoint
    );
  }

  let result_code: SyncResultCode | null = null;
  if (raw.result_code !== null && raw.result_code !== undefined) {
    result_code = requireEnum(raw, 'result_code', isSyncResultCode, endpoint);
  }

  return {
    operation_id: requireString(raw, 'operation_id', endpoint),
    branch_id: requireString(raw, 'branch_id', endpoint),
    branch_code: requireString(raw, 'branch_code', endpoint, {
      allowEmpty: true,
    }),
    branch_name: requireString(raw, 'branch_name', endpoint, {
      allowEmpty: true,
    }),
    branch_sequence: requireNonNegativeLong(raw, 'branch_sequence', endpoint),
    operation_type,
    processing_status: requireEnum(
      raw,
      'processing_status',
      isSyncProcessingStatus,
      endpoint
    ),
    result_code,
    received_at: checkedTimestamp(
      requireString(raw, 'received_at', endpoint),
      'received_at',
      endpoint
    ),
    is_head_of_line: requireBoolean(raw, 'is_head_of_line', endpoint),
    document_summary: normalizeSyncDocumentSummary(
      raw.document_summary,
      endpoint
    ),
    reconciliation_status: requireEnum(
      raw,
      'reconciliation_status',
      isSyncOperationReconciliationState,
      endpoint
    ),
    last_error_code: requireNullableString(raw, 'last_error_code', endpoint, {
      allowUndefined: true,
    }),
    last_error_message: requireNullableString(
      raw,
      'last_error_message',
      endpoint,
      { allowUndefined: true }
    ),
  };
}

/**
 * Validates and normalizes a `SyncDiscardOperationResponse`
 * (`POST /sync/operations/{operationId}/discard`).
 */
export function normalizeSyncDiscardOperationResponse(
  raw: unknown,
  endpoint?: string
): NormalizedSyncDiscardOperationResponse {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'SyncDiscardOperationResponse',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  let result_code: SyncResultCode | null = null;
  if (raw.result_code !== null && raw.result_code !== undefined) {
    result_code = requireEnum(raw, 'result_code', isSyncResultCode, endpoint);
  }

  return {
    operation_id: requireString(raw, 'operation_id', endpoint),
    branch_id: requireString(raw, 'branch_id', endpoint),
    branch_sequence: requireNonNegativeLong(raw, 'branch_sequence', endpoint),
    processing_status: requireEnum(
      raw,
      'processing_status',
      isSyncProcessingStatus,
      endpoint
    ),
    result_code,
    new_last_applied_sequence: requireNonNegativeLong(
      raw,
      'new_last_applied_sequence',
      endpoint
    ),
    reconciliation_id: requireString(raw, 'reconciliation_id', endpoint),
    reconciliation_status: requireEnum(
      raw,
      'reconciliation_status',
      isSyncReconciliationStatus,
      endpoint
    ),
  };
}

/**
 * Validates and normalizes a `SyncParkOperationResponse`
 * (`POST /sync/operations/{operationId}/park`).
 */
export function normalizeSyncParkOperationResponse(
  raw: unknown,
  endpoint?: string
): NormalizedSyncParkOperationResponse {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'SyncParkOperationResponse',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  let result_code: SyncResultCode | null = null;
  if (raw.result_code !== null && raw.result_code !== undefined) {
    result_code = requireEnum(raw, 'result_code', isSyncResultCode, endpoint);
  }

  const dependency_keys: string[] = [];
  if (raw.dependency_keys !== undefined && raw.dependency_keys !== null) {
    if (!Array.isArray(raw.dependency_keys)) {
      throw new ContractValidationError(
        formatValidationMessage(
          'dependency_keys',
          'must be an array',
          endpoint
        ),
        endpoint
      );
    }
    for (const key of raw.dependency_keys) {
      if (typeof key !== 'string') {
        throw new ContractValidationError(
          formatValidationMessage(
            'dependency_keys[]',
            'must contain strings',
            endpoint
          ),
          endpoint
        );
      }
      dependency_keys.push(key);
    }
  }

  return {
    operation_id: requireString(raw, 'operation_id', endpoint),
    branch_id: requireString(raw, 'branch_id', endpoint),
    branch_sequence: requireNonNegativeLong(raw, 'branch_sequence', endpoint),
    processing_status: requireEnum(
      raw,
      'processing_status',
      isSyncProcessingStatus,
      endpoint
    ),
    result_code,
    new_last_applied_sequence: requireNonNegativeLong(
      raw,
      'new_last_applied_sequence',
      endpoint
    ),
    parked_at: checkedTimestamp(
      requireString(raw, 'parked_at', endpoint),
      'parked_at',
      endpoint
    ),
    auto_parked: requireBoolean(raw, 'auto_parked', endpoint),
    is_dependency_opaque: requireBoolean(raw, 'is_dependency_opaque', endpoint),
    dependency_keys,
  };
}

/**
 * Validates and normalizes a `SyncConflictReconciliationDto`
 * (`GET /sync/reconciliations` and `POST /sync/reconciliations/{id}/resolve`).
 */
export function normalizeSyncConflictReconciliation(
  raw: unknown,
  endpoint?: string
): NormalizedSyncConflictReconciliation {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'SyncConflictReconciliationDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  const resolvedAtRaw = requireNullableString(raw, 'resolved_at', endpoint, {
    allowUndefined: true,
  });

  return {
    reconciliation_id: requireString(raw, 'reconciliation_id', endpoint),
    organization_id: requireString(raw, 'organization_id', endpoint),
    branch_id: requireString(raw, 'branch_id', endpoint),
    branch_code: requireString(raw, 'branch_code', endpoint, {
      allowEmpty: true,
    }),
    branch_name: requireString(raw, 'branch_name', endpoint, {
      allowEmpty: true,
    }),
    operation_id: requireString(raw, 'operation_id', endpoint),
    branch_sequence: requireNonNegativeLong(raw, 'branch_sequence', endpoint),
    operation_type: requireNullableString(raw, 'operation_type', endpoint, {
      allowUndefined: true,
    }),
    discarded_by_user_id: requireString(raw, 'discarded_by_user_id', endpoint),
    discarded_at: checkedTimestamp(
      requireString(raw, 'discarded_at', endpoint),
      'discarded_at',
      endpoint
    ),
    discard_reason_code: requireString(raw, 'discard_reason_code', endpoint),
    discard_reason_note: requireString(raw, 'discard_reason_note', endpoint),
    reconciliation_status: requireEnum(
      raw,
      'reconciliation_status',
      isSyncReconciliationStatus,
      endpoint
    ),
    resolution_note: requireNullableString(raw, 'resolution_note', endpoint, {
      allowUndefined: true,
    }),
    resolved_by_user_id: requireNullableString(
      raw,
      'resolved_by_user_id',
      endpoint,
      { allowUndefined: true }
    ),
    resolved_at:
      resolvedAtRaw === null
        ? null
        : checkedTimestamp(resolvedAtRaw, 'resolved_at', endpoint),
    extracted_summary_json: requireString(
      raw,
      'extracted_summary_json',
      endpoint,
      { allowEmpty: true }
    ),
  };
}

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
