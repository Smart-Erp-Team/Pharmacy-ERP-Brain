import { ApiClientError } from '../../../../lib/api/client';
import {
  type ErrorFeedback,
  formatFriendlyApiErrorMessage,
  isTechnicalProtocolField,
  queryErrorFeedback,
} from '../../../../lib/api/errorFormatting';
import { formatUtcTimestamp } from '../../../../lib/dateUtils';
import {
  formatBranchLabel,
  formatCurrencyAmount,
} from '../../../../lib/formatCurrencyAmount';
import {
  getPaymentMethodLabel,
  getPaymentStatusBadgeVariant,
} from '../../../../lib/formatters/enumLabels';
import type { BadgeVariant } from '../../../../components/ui/Badge';
import type { SelectOption } from '../../../../components/ui/Select';
import type {
  Branch,
  PaymentStatus,
  SalesInvoiceStatus,
} from '../../../../types/api';

export {
  formatCurrencyAmount,
  formatUtcTimestamp,
  getPaymentMethodLabel,
  getPaymentStatusBadgeVariant,
};

export function formatNumericQty(value: number | null | undefined): string {
  if (value === null || value === undefined || !Number.isFinite(value)) {
    return 'Unavailable';
  }
  return String(Number(value.toPrecision(12)));
}

export function formatTaxRatePercent(rate: number | null | undefined): string {
  if (rate === null || rate === undefined || !Number.isFinite(rate)) {
    return 'Unavailable';
  }
  return `${String(Number((rate * 100).toPrecision(6)))}%`;
}

export function formatPaymentStatusLabel(status: PaymentStatus): string {
  switch (status) {
    case 'PAID':
      return 'Paid';
    case 'PARTIALLY_REFUNDED':
      return 'Partially Refunded';
    case 'REFUNDED':
      return 'Refunded';
    default: {
      const exhaustive: never = status;
      return exhaustive;
    }
  }
}

export function getInvoiceStatusBadgeVariant(
  status: SalesInvoiceStatus
): BadgeVariant {
  switch (status) {
    case 'ISSUED':
      return 'neutral';
    default: {
      const exhaustive: never = status;
      return exhaustive;
    }
  }
}

export function buildBranchLabelMap(
  branches: readonly Branch[]
): ReadonlyMap<string, string> {
  const map = new Map<string, string>();
  for (const branch of branches) {
    map.set(branch.branch_id, formatBranchLabel(branch, branch.branch_id));
  }
  return map;
}

export function resolveBranchLabel(
  branchId: string,
  branchNameById: ReadonlyMap<string, string>
): string {
  return branchNameById.get(branchId) ?? `Branch ${branchId.slice(0, 8)}`;
}

export function buildBranchOptions(
  branches: readonly Branch[],
  branchNameById: ReadonlyMap<string, string>
): readonly SelectOption[] {
  return [
    { value: '', label: 'All branches' },
    ...branches.map((branch) => ({
      value: branch.branch_id,
      label: branchNameById.get(branch.branch_id) ?? branch.name,
    })),
  ];
}

export function formatInvoicesError(
  isError: boolean,
  error: unknown
): string | null {
  if (!isError) {
    return null;
  }
  const details =
    error instanceof ApiClientError &&
    (error.code === 'VALIDATION_ERROR' || error.status === 422)
      ? error.details
          .filter((detail) => !isTechnicalProtocolField(detail.field))
          .map((detail) => detail.issue)
      : undefined;
  return formatFriendlyApiErrorMessage(
    error,
    'Unable to load sales invoices.',
    details
  );
}

export function describeInvoicesQueryError(
  isError: boolean,
  error: unknown,
  fallbackTitle = 'Could not load sales invoices',
  fallbackMessage = 'Unable to load sales invoices.'
): (ErrorFeedback & { title: string; isRetryable: boolean }) | null {
  if (!isError) {
    return null;
  }
  return queryErrorFeedback(error, {
    fallbackTitle,
    fallbackMessage,
  });
}
