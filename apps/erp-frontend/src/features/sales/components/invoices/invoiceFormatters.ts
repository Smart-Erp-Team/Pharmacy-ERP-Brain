import type { BadgeVariant } from '../../../../components/ui/Badge';
import type { SelectOption } from '../../../../components/ui/Select';
import { ApiClientError } from '../../../../lib/api/client';
import type {
  Branch,
  PaymentMethod,
  PaymentStatus,
  SalesInvoiceStatus,
} from '../../../../types/api';

export function formatUtcTimestamp(value: string | null | undefined): string {
  if (!value || !value.trim()) {
    return 'Unavailable';
  }
  const ms = Date.parse(value);
  if (Number.isNaN(ms)) {
    return 'Unavailable';
  }
  const formatted = new Intl.DateTimeFormat('en-GB', {
    year: 'numeric',
    month: 'short',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
    timeZone: 'UTC',
    hour12: false,
  }).format(new Date(ms));
  return `${formatted} UTC`;
}

export function formatCurrencyAmount(
  value: number | null | undefined,
  currencyCode: string
): string {
  if (value === null || value === undefined || !Number.isFinite(value)) {
    return 'Unavailable';
  }
  const clean = String(Number(value.toPrecision(12)));
  const isNegative = clean.startsWith('-');
  const unsigned = isNegative ? clean.slice(1) : clean;
  const [intPart = '0', fracPart = ''] = unsigned.split('.');
  const formattedFrac =
    fracPart.length <= 2 ? fracPart.padEnd(2, '0') : fracPart;
  const prefix = isNegative ? '-' : '';
  return `${prefix}${currencyCode} ${intPart}.${formattedFrac}`;
}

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
      return 'Partially refunded';
    case 'REFUNDED':
      return 'Refunded';
    default: {
      const exhaustive: never = status;
      return exhaustive;
    }
  }
}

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

export function getPaymentMethodLabel(method: PaymentMethod): string {
  switch (method) {
    case 'CASH':
      return 'Cash';
    default: {
      const exhaustive: never = method;
      return exhaustive;
    }
  }
}

export function buildBranchLabelMap(
  branches: readonly Branch[]
): ReadonlyMap<string, string> {
  const map = new Map<string, string>();
  for (const branch of branches) {
    const code = branch.branch_code.trim();
    const name = branch.name.trim();
    const label =
      code && name ? `${code} — ${name}` : name || code || branch.branch_id;
    map.set(branch.branch_id, label);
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
  return error instanceof ApiClientError
    ? error.message
    : 'Unable to load sales invoices.';
}
