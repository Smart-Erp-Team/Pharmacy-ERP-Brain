import type { BadgeVariant } from '../../../../components/ui/Badge';
import type { SelectOption } from '../../../../components/ui/Select';
import type { Branch } from '../../../branches';
import type {
  InventoryTransactionStatus,
  InventoryTransactionType,
  NormalizedSalesInvoiceLine,
  ReturnDisposition,
  SalesPaymentStatus,
  SalesRefundStatus,
  SalesReturnStatus,
} from '../../../../types/api';

const UNAVAILABLE_LABEL = 'Unavailable';

export function formatCurrencyAmount(
  value: number | null | undefined,
  currencyCode?: string | null
): string {
  if (value === null || value === undefined || !Number.isFinite(value)) {
    return UNAVAILABLE_LABEL;
  }

  const normalized = Object.is(value, -0) ? 0 : value;
  const formatted = new Intl.NumberFormat('en-US', {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  }).format(normalized);

  const code = currencyCode?.trim();
  return code ? `${formatted} ${code}` : formatted;
}

export function formatQuantityValue(value: number | null | undefined): string {
  if (value === null || value === undefined || !Number.isFinite(value)) {
    return UNAVAILABLE_LABEL;
  }

  const normalized = Object.is(value, -0) ? 0 : value;
  return new Intl.NumberFormat('en-US', {
    minimumFractionDigits: 0,
    maximumFractionDigits: 4,
  }).format(normalized);
}

export function formatSoldLineQty(
  enteredQty: number,
  uomCode: string | null | undefined,
  quantityBase: number
): string {
  const uomLabel = uomCode?.trim() || 'Unit';
  return `${formatQuantityValue(enteredQty)} ${uomLabel} (${formatQuantityValue(quantityBase)} base units)`;
}

export function formatDateTime(iso: string | null | undefined): string {
  const trimmed = iso?.trim();
  if (!trimmed) {
    return UNAVAILABLE_LABEL;
  }

  const parsed = new Date(trimmed);
  if (Number.isNaN(parsed.getTime())) {
    return trimmed;
  }

  return new Intl.DateTimeFormat('en-US', {
    dateStyle: 'medium',
    timeStyle: 'short',
  }).format(parsed);
}

export function getReturnStatusBadgeVariant(
  status: SalesReturnStatus
): BadgeVariant {
  switch (status) {
    case 'POSTED':
      return 'success';
    case 'DRAFT':
      return 'warning';
    case 'CANCELLED':
      return 'danger';
    default: {
      const exhaustive: never = status;
      return exhaustive;
    }
  }
}

export function getRefundStatusBadgeVariant(
  status: SalesRefundStatus
): BadgeVariant {
  switch (status) {
    case 'REFUNDED':
      return 'success';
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

export function getDispositionBadgeVariant(
  disposition: ReturnDisposition
): BadgeVariant {
  switch (disposition) {
    case 'RESTOCK':
      return 'success';
    case 'QUARANTINE':
      return 'warning';
    case 'SCRAP':
      return 'danger';
    default: {
      const exhaustive: never = disposition;
      return exhaustive;
    }
  }
}

export function getMovementTypeBadgeVariant(
  type: InventoryTransactionType
): BadgeVariant {
  switch (type) {
    case 'SALES_RETURN_IN':
      return 'info';
    case 'SCRAP_OUT':
      return 'danger';
    default:
      return 'neutral';
  }
}

export function getMovementStatusBadgeVariant(
  status: InventoryTransactionStatus
): BadgeVariant {
  switch (status) {
    case 'POSTED':
      return 'success';
    case 'DRAFT':
      return 'warning';
    case 'CANCELLED':
      return 'danger';
    default: {
      const exhaustive: never = status;
      return exhaustive;
    }
  }
}

export function getInvoicePaymentStatusBadgeVariant(
  status: SalesPaymentStatus
): BadgeVariant {
  switch (status) {
    case 'PAID':
      return 'success';
    case 'PARTIALLY_REFUNDED':
      return 'warning';
    case 'REFUNDED':
      return 'neutral';
    default: {
      const exhaustive: never = status;
      return exhaustive;
    }
  }
}

export function formatInvoiceLineOptionLabel(
  line: NormalizedSalesInvoiceLine
): string {
  const name = line.product_name ?? line.product_sku ?? line.product_id;
  const sold = formatSoldLineQty(
    line.entered_qty,
    line.uom_code,
    line.quantity_base
  );
  return `${name} — Sold: ${sold}`;
}

export function buildInvoiceLineOptions(
  invoiceLines: readonly NormalizedSalesInvoiceLine[]
): SelectOption[] {
  return invoiceLines.map((line) => ({
    value: line.invoice_line_id,
    label: formatInvoiceLineOptionLabel(line),
  }));
}

export function formatSoldLineDetailCaption(
  line: NormalizedSalesInvoiceLine
): string {
  const sold = formatSoldLineQty(
    line.entered_qty,
    line.uom_code,
    line.quantity_base
  );
  if (line.conversion_snapshot === 1) {
    return `Sold: ${sold}`;
  }
  const uomLabel = line.uom_code?.trim() || 'Unit';
  return `Sold: ${sold} · 1 ${uomLabel} = ${formatQuantityValue(line.conversion_snapshot)} base units`;
}

export function buildBranchLabelsMap(
  branches: readonly Branch[]
): ReadonlyMap<string, string> {
  return new Map(
    branches.map((branch) => [
      branch.branch_id,
      `${branch.branch_code} — ${branch.name}`,
    ])
  );
}
