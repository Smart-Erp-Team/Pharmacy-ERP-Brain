import type { BadgeVariant } from '../../components/ui/Badge';
import type { PaymentStatus, SalesRefundStatus } from '../../types/api';

const EXPLICIT_ENUM_LABELS: Readonly<Record<string, string>> = {
  NOT_REFUNDED: 'Pending Refund',
  PARTIALLY_REFUNDED: 'Partially Refunded',
  REFUNDED: 'Refunded',
  PAID: 'Paid',
  ISSUED: 'Issued',
  DRAFT: 'Draft',
  POSTED: 'Posted',
  COMPLETED: 'Completed',
  CANCELLED: 'Cancelled',
  CASH: 'Cash',
  OPENING_BALANCE: 'Opening Balance',
  ADJUSTMENT_IN: 'Adjustment In',
  ADJUSTMENT_OUT: 'Adjustment Out',
  SALE_ISSUE: 'Sale Issue',
  SALES_RETURN_IN: 'Sales Return In',
  PURCHASE_RECEIPT: 'Purchase Receipt',
  VENDOR_RETURN_OUT: 'Vendor Return Out',
  SCRAP_OUT: 'Scrap Out',
  REVERSAL: 'Reversal',
  CUSTOMER_EXCHANGE: 'Customer Exchange',
};

function titleCaseToken(token: string): string {
  if (!token) return '';
  return token[0].toUpperCase() + token.slice(1).toLowerCase();
}

/**
 * Humanizes `SCREAMING_SNAKE_CASE` enum values and reason codes for display.
 * Uses explicit copy overrides where domain phrasing differs (e.g.
 * `NOT_REFUNDED` -> `Pending Refund`).
 */
export function humanizeEnumCode(
  value: string | null | undefined,
  fallback = 'Unavailable'
): string {
  const trimmed = value?.trim();
  if (!trimmed) {
    return fallback;
  }
  const normalizedKey = trimmed.toUpperCase();
  const explicit = EXPLICIT_ENUM_LABELS[normalizedKey];
  if (explicit) {
    return explicit;
  }
  if (/^[A-Z0-9]+(?:_[A-Z0-9]+)*$/.test(trimmed)) {
    return trimmed.split('_').map(titleCaseToken).join(' ');
  }
  if (/^[a-z0-9]+(?:_[a-z0-9]+)+$/.test(trimmed)) {
    return trimmed.split('_').map(titleCaseToken).join(' ');
  }
  return trimmed;
}

export interface EnumLabelMeta {
  readonly label: string;
  readonly title?: string;
}

/** Returns a humanized display label paired with the raw code as tooltip text. */
export function getEnumLabelMeta(
  value: string | null | undefined,
  fallback = 'Unavailable'
): EnumLabelMeta {
  const trimmed = value?.trim();
  if (!trimmed) {
    return { label: fallback };
  }
  const label = humanizeEnumCode(trimmed, fallback);
  return label === trimmed ? { label } : { label, title: trimmed };
}

/** Unified semantic badge tone for invoice payment statuses. */
export function getPaymentStatusBadgeVariant(
  status: PaymentStatus
): BadgeVariant {
  switch (status) {
    case 'PAID':
      return 'success';
    case 'PARTIALLY_REFUNDED':
      return 'warning';
    case 'REFUNDED':
      return 'info';
    default: {
      const exhaustive: never = status;
      return exhaustive;
    }
  }
}

/** Unified semantic badge tone for sales return refund statuses. */
export function getRefundStatusBadgeVariant(
  status: SalesRefundStatus
): BadgeVariant {
  switch (status) {
    case 'REFUNDED':
      return 'info';
    case 'PARTIALLY_REFUNDED':
      return 'warning';
    case 'NOT_REFUNDED':
      return 'neutral';
    default: {
      const exhaustive: never = status;
      return exhaustive;
    }
  }
}
