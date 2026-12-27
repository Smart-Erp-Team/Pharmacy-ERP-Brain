import type { BadgeVariant } from '../../components/ui/Badge';
import type {
  PaymentMethod,
  PaymentStatus,
  SalesRefundStatus,
} from '../../types/api';

const EXPLICIT_ENUM_LABELS: Readonly<Record<string, string>> = {
  NOT_REFUNDED: 'Pending Refund',
  PARTIALLY_REFUNDED: 'Partially Refunded',
  REFUNDED: 'Refunded',
  PAID: 'Paid',
  ISSUED: 'Completed',
  DRAFT: 'Draft',
  POSTED: 'Completed',
  COMPLETED: 'Completed',
  CANCELLED: 'Cancelled',
  CASH: 'Cash',
  OPENING_BALANCE: 'Opening Stock',
  ADJUSTMENT_IN: 'Stock Added',
  ADJUSTMENT_OUT: 'Stock Removed',
  SALE_ISSUE: 'Sale',
  SALES_RETURN_IN: 'Customer Return',
  PURCHASE_RECEIPT: 'Purchase Receipt',
  VENDOR_RETURN_OUT: 'Supplier Return',
  SCRAP_OUT: 'Disposed',
  REVERSAL: 'Reversal',
  RESTOCK: 'Return to Shelf',
  QUARANTINE: 'Hold for Inspection',
  SCRAP: 'Damaged / Dispose',
  SELLABLE: 'Sellable Shelf',
  DAMAGED: 'Damaged Area',
  AVAILABLE: 'Available',
  QUARANTINED: 'Quarantined',
  EXPIRED: 'Expired',
  RECALLED: 'Recalled',
  DAMAGED_PACKAGING: 'Damaged Packaging',
  CUSTOMER_EXCHANGE: 'Customer Exchange',
  CYCLE_COUNT_SURPLUS: 'Stock Count Surplus',
  CYCLE_COUNT_SHORTAGE: 'Stock Count Shortage',
  PARKED: 'Parked (Bypassed)',
  DEPENDENCY_PARKED: 'Waiting on Earlier Parked Update',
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

/** Returns a plain-language label for sales order statuses (`DRAFT` → `Held`). */
export function getSalesOrderStatusLabel(
  status: string | null | undefined
): string {
  const key = status?.trim().toUpperCase();
  switch (key) {
    case 'DRAFT':
      return 'Held';
    case 'COMPLETED':
      return 'Completed';
    case 'CANCELLED':
      return 'Cancelled';
    default:
      return humanizeEnumCode(status);
  }
}

/** Returns a plain-language label for sales return line dispositions. */
export function getReturnDispositionLabel(
  disposition: string | null | undefined
): string {
  return humanizeEnumCode(disposition);
}

/** Returns a plain-language label for storage location types. */
export function getLocationTypeLabel(
  locationType: string | null | undefined
): string {
  return humanizeEnumCode(locationType);
}

/** Returns a plain-language label for batch quality statuses. */
export function getBatchQualityLabel(
  status: string | null | undefined
): string {
  return humanizeEnumCode(status);
}

/** Returns a plain-language label for inventory ledger transaction types. */
export function getInventoryTxnTypeLabel(
  transactionType: string | null | undefined
): string {
  return humanizeEnumCode(transactionType);
}

/** Returns a plain-language label for payment/refund methods. */
export function getPaymentMethodLabel(
  method: PaymentMethod | string | null | undefined
): string {
  if (method === 'CASH') {
    return 'Cash';
  }
  return humanizeEnumCode(method);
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
