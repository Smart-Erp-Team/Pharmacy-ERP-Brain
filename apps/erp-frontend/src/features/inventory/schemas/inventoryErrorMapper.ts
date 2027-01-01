import {
  formatApiErrorText,
  formatFriendlyApiErrorMessage,
  formatTransportErrorMessage,
  getApiErrorTitle,
  getRuntimeModeMismatchKind,
  getServerSupportTraceId,
  isTechnicalProtocolField,
  normalizeWireFieldPath,
  type ErrorFeedback,
} from '../../../lib/api/errorFormatting';
import type { FieldValues, Path, UseFormSetError } from 'react-hook-form';
import { ApiClientError } from '../../../lib/api/client';
import type { InventoryAdjustmentFormValues } from './inventoryAdjustmentSchema';
import type {
  CreateLocationFormValues,
  EditLocationFormValues,
} from './inventoryLocationSchema';

const LINE_FIELD_PATTERN = /^lines(?:\[(\d+)\]|\.(\d+))\.([a-z_]+)$/;

export interface AdjustmentFieldMapContext {
  readonly lineCount?: number;
  readonly nonLotLineIndices?: ReadonlySet<number>;
}

function mapCreateLocationField(
  field: string
): Path<CreateLocationFormValues> | null {
  switch (normalizeWireFieldPath(field)) {
    case 'location_code':
      return 'location_code';
    case 'name':
      return 'name';
    case 'location_type':
      return 'location_type';
    case 'is_sellable':
      return 'is_sellable';
    default:
      return null;
  }
}

function mapEditLocationField(
  field: string
): Path<EditLocationFormValues> | null {
  switch (normalizeWireFieldPath(field)) {
    case 'name':
      return 'name';
    case 'is_sellable':
      return 'is_sellable';
    case 'is_active':
      return 'is_active';
    default:
      return null;
  }
}

function mapAdjustmentField(
  field: string,
  transactionType?: InventoryAdjustmentFormValues['transaction_type'],
  isOtherReason = false,
  context?: AdjustmentFieldMapContext
): Path<InventoryAdjustmentFormValues> | null {
  const normalized = normalizeWireFieldPath(field);
  switch (normalized) {
    case 'reason_code':
      return isOtherReason ? 'custom_reason' : 'reason_code';
    case 'note':
      return 'note';
    case 'reverses_inventory_txn_id':
      return transactionType && transactionType !== 'REVERSAL'
        ? null
        : 'reverses_inventory_txn_id';
    case 'lines':
      return transactionType === 'REVERSAL' ? null : 'lines';
    default: {
      const match = LINE_FIELD_PATTERN.exec(normalized);
      if (!match || transactionType === 'REVERSAL') {
        return null;
      }
      const rawIndex = match[1] ?? match[2] ?? '';
      const subField = match[3] ?? '';
      const index = Number.parseInt(rawIndex, 10);
      if (!Number.isInteger(index) || index < 0) {
        return null;
      }
      if (context?.lineCount !== undefined && index >= context.lineCount) {
        return null;
      }

      switch (subField) {
        case 'product_id':
          return `lines.${index}.product_id`;
        case 'product_uom_id':
          return `lines.${index}.product_uom_id`;
        case 'location_id':
          return `lines.${index}.location_id`;
        case 'batch_number':
          return context?.nonLotLineIndices?.has(index)
            ? null
            : `lines.${index}.batch_number`;
        case 'manufactured_on':
          return context?.nonLotLineIndices?.has(index)
            ? null
            : `lines.${index}.manufactured_on`;
        case 'expires_on':
          return context?.nonLotLineIndices?.has(index)
            ? null
            : `lines.${index}.expires_on`;
        case 'entered_qty':
        case 'quantity':
          return `lines.${index}.entered_qty`;
        case 'unit_cost_entered':
          return transactionType === 'ADJUSTMENT_OUT'
            ? null
            : `lines.${index}.unit_cost_entered`;
        default:
          return null;
      }
    }
  }
}

function requiresTopLevelBanner(error: ApiClientError): boolean {
  return (
    error.status === 400 ||
    error.status === 403 ||
    error.status === 404 ||
    error.status === 409 ||
    (error.status !== undefined && error.status >= 500) ||
    error.code === 'MALFORMED_REQUEST' ||
    error.code === 'FORBIDDEN' ||
    error.code === 'FORBIDDEN_BRANCH' ||
    error.code === 'NOT_FOUND' ||
    error.code === 'OUT_OF_STOCK' ||
    error.code === 'CONFLICT' ||
    error.code === 'INVALID_STATE_TRANSITION' ||
    error.code === 'IDEMPOTENCY_MISMATCH' ||
    error.code === 'EXPIRY_POLICY_VIOLATION' ||
    error.code === 'INTERNAL_SERVER_ERROR'
  );
}

export function formatInventoryMutationError(
  error: unknown,
  fallbackMessage: string
): string {
  if (!(error instanceof ApiClientError)) {
    return formatTransportErrorMessage(error, fallbackMessage);
  }

  const runtimeMismatch = getRuntimeModeMismatchKind(error);
  if (runtimeMismatch === 'cloud-only') {
    return 'Storage locations can only be managed in Central Office (Cloud). Switch to Central Office and try again.';
  }
  if (runtimeMismatch === 'branch-local-only') {
    return 'Stock adjustments can only be posted on a Branch Terminal (BranchLocal). Switch to your Branch Terminal and try again.';
  }

  if (error.code === 'FORBIDDEN_BRANCH') {
    const nonProtocolIssues = error.details
      .filter((detail) => !isTechnicalProtocolField(detail.field))
      .map((detail) => detail.issue);
    return formatFriendlyApiErrorMessage(
      error,
      'You do not have access to the selected branch.',
      nonProtocolIssues
    );
  }

  if (error.code === 'FORBIDDEN' || error.status === 403) {
    const nonProtocolIssues = error.details
      .filter((detail) => !isTechnicalProtocolField(detail.field))
      .map((detail) => detail.issue);
    return formatFriendlyApiErrorMessage(
      error,
      'You do not have permission to perform this inventory action.',
      nonProtocolIssues
    );
  }

  const nonProtocolIssues = error.details
    .filter((detail) => !isTechnicalProtocolField(detail.field))
    .map((detail) => detail.issue);

  return formatFriendlyApiErrorMessage(
    error,
    fallbackMessage,
    nonProtocolIssues
  );
}

export function inventoryFormErrorFeedback(
  error: unknown,
  message: string | null,
  fallbackTitle: string
): ErrorFeedback | null {
  if (!message) {
    return null;
  }
  return {
    title: getApiErrorTitle(error, fallbackTitle),
    message,
    supportRef: getServerSupportTraceId(error),
  };
}

function applyMappedApiError<TFieldValues extends FieldValues>(
  error: unknown,
  fallbackMessage: string,
  setError: UseFormSetError<TFieldValues>,
  mapField: (field: string) => Path<TFieldValues> | null,
  mapDuplicateConflictField?: (message: string) => Path<TFieldValues> | null
): string | null {
  if (!(error instanceof ApiClientError)) {
    return formatTransportErrorMessage(error, fallbackMessage);
  }

  const runtimeMismatch = getRuntimeModeMismatchKind(error);
  if (runtimeMismatch === 'cloud-only') {
    return 'Storage locations can only be managed in Central Office (Cloud). Switch to Central Office and try again.';
  }
  if (runtimeMismatch === 'branch-local-only') {
    return 'Stock adjustments can only be posted on a Branch Terminal (BranchLocal). Switch to your Branch Terminal and try again.';
  }

  if (error.code === 'IDEMPOTENCY_MISMATCH') {
    return formatFriendlyApiErrorMessage(error, fallbackMessage);
  }

  if (error.code === 'FORBIDDEN_BRANCH') {
    const nonProtocolIssues = error.details
      .filter((detail) => !isTechnicalProtocolField(detail.field))
      .map((detail) => detail.issue);
    return formatFriendlyApiErrorMessage(
      error,
      'You do not have access to the selected branch.',
      nonProtocolIssues
    );
  }

  if (error.code === 'FORBIDDEN' || error.status === 403) {
    const nonProtocolIssues = error.details
      .filter((detail) => !isTechnicalProtocolField(detail.field))
      .map((detail) => detail.issue);
    return formatFriendlyApiErrorMessage(
      error,
      'You do not have permission to perform this inventory action.',
      nonProtocolIssues
    );
  }

  if (error.code === 'MALFORMED_REQUEST' || error.status === 400) {
    const nonProtocolIssues = error.details
      .filter((detail) => !isTechnicalProtocolField(detail.field))
      .map((detail) => detail.issue);
    return formatFriendlyApiErrorMessage(
      error,
      fallbackMessage,
      nonProtocolIssues
    );
  }

  let mappedFieldError = false;
  const unmappedIssues: string[] = [];

  for (const detail of error.details) {
    if (isTechnicalProtocolField(detail.field)) {
      continue;
    }
    if (!detail.field) {
      unmappedIssues.push(formatApiErrorText(detail.issue));
      continue;
    }
    const targetPath = mapField(detail.field);
    if (targetPath) {
      setError(targetPath, {
        type: 'server',
        message: formatApiErrorText(detail.issue),
      });
      mappedFieldError = true;
    } else {
      unmappedIssues.push(formatApiErrorText(detail.issue));
    }
  }

  if (
    error.status === 409 &&
    error.code === 'CONFLICT' &&
    !mappedFieldError &&
    mapDuplicateConflictField
  ) {
    const conflictField = mapDuplicateConflictField(error.message);
    if (conflictField) {
      setError(conflictField, {
        type: 'server',
        message: formatApiErrorText(error.message),
      });
    }
  }

  if (
    !mappedFieldError ||
    unmappedIssues.length > 0 ||
    requiresTopLevelBanner(error)
  ) {
    return formatFriendlyApiErrorMessage(
      error,
      fallbackMessage,
      unmappedIssues
    );
  }

  return null;
}

function isCreateLocationSetError(
  _setError:
    | UseFormSetError<CreateLocationFormValues>
    | UseFormSetError<EditLocationFormValues>,
  mode: 'create' | 'edit'
): _setError is UseFormSetError<CreateLocationFormValues> {
  return mode === 'create';
}

export function applyCreateLocationFormApiError(
  error: unknown,
  setError: UseFormSetError<CreateLocationFormValues>
): string | null {
  return applyMappedApiError(
    error,
    'Unable to save inventory location. Please try again.',
    setError,
    mapCreateLocationField,
    (message) =>
      /location.*code.*already exists/i.test(message) ? 'location_code' : null
  );
}

export function applyEditLocationFormApiError(
  error: unknown,
  setError: UseFormSetError<EditLocationFormValues>
): string | null {
  return applyMappedApiError(
    error,
    'Unable to update inventory location. Please try again.',
    setError,
    mapEditLocationField
  );
}

export function applyLocationFormApiError(
  error: unknown,
  setError: UseFormSetError<CreateLocationFormValues>,
  mode?: 'create'
): string | null;
export function applyLocationFormApiError(
  error: unknown,
  setError: UseFormSetError<EditLocationFormValues>,
  mode?: 'edit'
): string | null;
export function applyLocationFormApiError(
  error: unknown,
  setError:
    | UseFormSetError<CreateLocationFormValues>
    | UseFormSetError<EditLocationFormValues>,
  mode: 'create' | 'edit' = 'create'
): string | null {
  if (isCreateLocationSetError(setError, mode)) {
    return applyCreateLocationFormApiError(error, setError);
  }
  return applyEditLocationFormApiError(error, setError);
}

const GENERIC_INVALID_STATE_TRANSITION_MESSAGE =
  'The requested state transition is not allowed for this document or transaction.';

export function applyAdjustmentFormApiError(
  error: unknown,
  setError: UseFormSetError<InventoryAdjustmentFormValues>,
  transactionType?: InventoryAdjustmentFormValues['transaction_type'],
  isOtherReason = false,
  context?: AdjustmentFieldMapContext
): string | null {
  if (error instanceof ApiClientError) {
    if (error.code === 'IDEMPOTENCY_MISMATCH') {
      return 'This submission conflicted with an earlier request. Reset or reload the form and check Stock History before retrying.';
    }

    if (error.code === 'OUT_OF_STOCK') {
      if (transactionType === 'REVERSAL') {
        return 'Stock from this inbound adjustment has already been consumed or moved and cannot be reversed.';
      }
      if (
        transactionType === 'ADJUSTMENT_OUT' &&
        (!error.message.trim() ||
          /eligible sellable stock/i.test(error.message))
      ) {
        return 'Not enough stock on hand in the selected batch and location to remove the requested quantity.';
      }
    }

    if (
      error.code === 'INVALID_STATE_TRANSITION' &&
      (!error.message.trim() ||
        error.message === GENERIC_INVALID_STATE_TRANSITION_MESSAGE)
    ) {
      if (transactionType === 'REVERSAL') {
        return 'This stock entry can no longer be undone. It may have already been reversed or linked to a sale or purchase.';
      }
      if (transactionType === 'OPENING_BALANCE') {
        return 'Opening stock can only be recorded once for a medicine, batch, and location with no prior stock history. Use Add Stock instead.';
      }
    }

    if (
      transactionType === 'REVERSAL' &&
      error.code === 'NOT_FOUND' &&
      !getRuntimeModeMismatchKind(error) &&
      error.message === 'The requested resource could not be found.'
    ) {
      return 'The selected stock entry could not be found in this branch.';
    }
  }

  return applyMappedApiError(
    error,
    'Unable to submit inventory adjustment. Please try again.',
    setError,
    (field) =>
      mapAdjustmentField(field, transactionType, isOtherReason, context)
  );
}
