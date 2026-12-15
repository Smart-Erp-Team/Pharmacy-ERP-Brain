import {
  formatApiErrorText,
  formatApiErrorMessage,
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

export const SETTLE_REFUND_NOTE_MAX_LENGTH = 500;

export const SETTLE_REFUND_CLOUD_TOOLTIP =
  'Switch to BranchLocal to settle cash refund';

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
 * and formats `409 INVALID_STATE_TRANSITION` or unexpected errors for the top-level modal Alert.
 */
export function applySettleRefundApiError(
  error: unknown,
  setError: UseFormSetError<SettleRefundFormValues>
): string | null {
  if (error instanceof RefundStorageError) return error.message;
  if (!(error instanceof ApiClientError)) {
    return 'Unable to settle cash refund. Check your connection and retry.';
  }

  let mappedFieldError = false;
  const unmappedIssues: string[] = [];

  for (const detail of error.details) {
    const trimmedField = detail.field?.trim() ?? '';
    const trimmedIssue = formatApiErrorText(detail.issue);
    if (trimmedField === 'note') {
      setError('note', { type: 'server', message: trimmedIssue });
      mappedFieldError = true;
    } else if (trimmedIssue) {
      unmappedIssues.push(trimmedIssue);
    }
  }

  const requiresBanner =
    !mappedFieldError ||
    unmappedIssues.length > 0 ||
    error.status === 409 ||
    error.code === 'INVALID_STATE_TRANSITION' ||
    error.status === 403 ||
    error.status === 404 ||
    (error.status !== undefined && error.status >= 500);

  if (!requiresBanner) {
    return null;
  }

  const message = formatApiErrorMessage(
    error,
    'The request failed. Please try again.'
  );
  if (unmappedIssues.length > 0) {
    const joined = unmappedIssues.join(' ');
    if (!joined.includes(message)) {
      return `${message} ${joined}`;
    }
    return joined;
  }
  return message;
}
