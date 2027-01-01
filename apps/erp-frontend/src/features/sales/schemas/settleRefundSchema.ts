import axios from 'axios';
import {
  type ErrorFeedback,
  formatApiErrorText,
  formatFriendlyApiErrorMessage,
  formatRuntimeModeMismatchMessage,
  formatTransportErrorMessage,
  getApiErrorTitle,
  getRuntimeModeMismatchKind,
  getServerSupportTraceId,
  isTechnicalProtocolField,
  normalizeWireFieldPath,
} from '../../../lib/api/errorFormatting';
import type { UseFormSetError } from 'react-hook-form';
import { z } from 'zod';
import { ApiClientError } from '../../../lib/api/client';
import { RefundStorageError } from '../../../lib/api/posSessionStorage';
import { hasPermission } from '../../../lib/auth/permissions';
import type {
  NormalizedSalesReturn,
  PermissionScope,
  SalesRefundStatus,
  SalesReturnStatus,
  Uuid,
} from '../../../types/api';
import { SalesReturnAttemptConflictError } from '../hooks/useSalesReturns';

export const SETTLE_REFUND_NOTE_MAX_LENGTH = 500;

export const SETTLE_REFUND_CLOUD_TOOLTIP =
  'Switch to a Branch Terminal to settle cash refund';

export interface SettleRefundTarget {
  readonly branchId: Uuid;
  readonly returnId: Uuid;
  readonly returnNo: string;
  readonly invoiceId: Uuid;
  readonly refundAmount: number;
  readonly currencyCode?: string | null;
}

export const settleRefundSchema = z.object({
  note: z
    .string()
    .max(
      SETTLE_REFUND_NOTE_MAX_LENGTH,
      `Note must be at most ${SETTLE_REFUND_NOTE_MAX_LENGTH} characters.`
    ),
});

export type SettleRefundFormValues = z.infer<typeof settleRefundSchema>;

export const SETTLE_REFUND_DEFAULT_VALUES: SettleRefundFormValues = {
  note: '',
};

export function formatSettleAmountDisplay(
  target: SettleRefundTarget | null,
  formatCurrency: (
    value: number | null | undefined,
    currencyCode?: string | null
  ) => string
): string {
  if (!target) {
    return 'Unavailable';
  }
  if (target.refundAmount > 0) {
    return formatCurrency(target.refundAmount, target.currencyCode);
  }
  const suffix = target.currencyCode ? ` (${target.currencyCode})` : '';
  return `Calculated at settlement${suffix}`;
}

export function buildSettleTargetFromDetail(
  detail: {
    branch_id: Uuid;
    return_id: Uuid;
    return_no: string;
    invoice_id: Uuid;
    refund_amount: number;
  },
  currencyCode?: string | null
): SettleRefundTarget {
  return {
    branchId: detail.branch_id,
    returnId: detail.return_id,
    returnNo: detail.return_no,
    invoiceId: detail.invoice_id,
    refundAmount: detail.refund_amount,
    currencyCode,
  };
}

export function formatSettleSuccessMessage(
  result: Pick<NormalizedSalesReturn, 'return_no' | 'refund_amount'>,
  currencyCode: string | null | undefined,
  formatCurrency: (
    value: number | null | undefined,
    code?: string | null
  ) => string
): string {
  return `Cash refund settled for ${result.return_no} (${formatCurrency(result.refund_amount, currencyCode)}).`;
}

export function canShowSettleRefundAction(
  status: SalesReturnStatus,
  refundStatus: SalesRefundStatus,
  scopes: readonly PermissionScope[] | undefined
): boolean {
  return (
    status === 'POSTED' &&
    refundStatus === 'NOT_REFUNDED' &&
    hasPermission(scopes, 'return:write')
  );
}

/**
 * Maps backend `422` field errors (`field: 'note'`) onto RHF via `setError`,
 * and formats `409 INVALID_STATE_TRANSITION`, runtime-mode `404`, `400`, or
 * unexpected errors for the top-level modal Alert.
 */
export function applySettleRefundApiError(
  error: unknown,
  setError: UseFormSetError<SettleRefundFormValues>
): string | null {
  if (
    error instanceof RefundStorageError ||
    error instanceof SalesReturnAttemptConflictError
  ) {
    return error.message;
  }
  if (!(error instanceof ApiClientError)) {
    const fallback =
      'Unable to settle cash refund. Check your connection and retry.';
    if (axios.isAxiosError(error)) {
      return formatTransportErrorMessage(error, fallback);
    }
    return fallback;
  }

  const runtimeMismatch = getRuntimeModeMismatchKind(error);
  if (runtimeMismatch) {
    return formatRuntimeModeMismatchMessage(runtimeMismatch);
  }

  let mappedFieldError = false;
  const unmappedIssues: string[] = [];

  for (const detail of error.details) {
    const trimmedField = normalizeWireFieldPath(detail.field ?? '');
    const trimmedIssue = formatApiErrorText(detail.issue, '');
    if (isTechnicalProtocolField(trimmedField)) {
      continue;
    }
    if (trimmedField === 'note') {
      setError('note', {
        type: 'server',
        message: trimmedIssue || 'Please review this value.',
      });
      mappedFieldError = true;
    } else if (trimmedIssue) {
      unmappedIssues.push(trimmedIssue);
    }
  }

  const requiresBanner =
    !mappedFieldError ||
    unmappedIssues.length > 0 ||
    error.status === 400 ||
    error.code === 'MALFORMED_REQUEST' ||
    error.status === 409 ||
    error.code === 'INVALID_STATE_TRANSITION' ||
    error.code === 'IDEMPOTENCY_MISMATCH' ||
    error.status === 403 ||
    error.status === 404 ||
    (error.status !== undefined && error.status >= 500);

  if (!requiresBanner) {
    return null;
  }

  return formatFriendlyApiErrorMessage(
    error,
    'The request failed. Please try again.',
    unmappedIssues
  );
}

export function mapSettleRefundApiError(
  error: unknown,
  setError: UseFormSetError<SettleRefundFormValues>
): ErrorFeedback | null {
  const message = applySettleRefundApiError(error, setError);
  if (!message) {
    return null;
  }
  const title =
    error instanceof SalesReturnAttemptConflictError
      ? 'Pending refund conflict'
      : error instanceof ApiClientError &&
          error.code === 'INVALID_STATE_TRANSITION'
        ? 'Refund status changed'
        : getApiErrorTitle(error, 'Could not settle cash refund', {
            notFoundTitle: 'Sales return not found',
          });
  return {
    title,
    message,
    supportRef: getServerSupportTraceId(error),
  };
}
