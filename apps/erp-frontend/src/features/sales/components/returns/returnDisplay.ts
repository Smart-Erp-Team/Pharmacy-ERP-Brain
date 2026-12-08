import type { BadgeVariant } from '../../../../components/ui/Badge';
import type { SelectOption } from '../../../../components/ui/Select';
import type { Branch } from '../../../branches';
import type { ProductUom } from '../../../products';
import type {
  InventoryTransactionStatus,
  InventoryTransactionType,
  NormalizedEligibleReturnApprover,
  NormalizedSalesInvoiceLine,
  ReturnDisposition,
  SalesPaymentStatus,
  SalesRefundStatus,
  SalesReturnStatus,
} from '../../../../types/api';
import {
  parsePositiveIntegerQuantity,
  roundQuantity,
} from '../../schemas/salesReturnSchema';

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

export function formatApproverOptionLabel(
  approver: NormalizedEligibleReturnApprover
): string {
  return `${approver.full_name} (${approver.role} · ${approver.job_title})`;
}

export function filterEligibleApprovers(
  approvers: readonly NormalizedEligibleReturnApprover[],
  query: string,
  isOpen: boolean,
  selectedLabel: string
): readonly NormalizedEligibleReturnApprover[] {
  const trimmed = query.trim().toLowerCase();
  if (!trimmed || (isOpen && selectedLabel && query === selectedLabel)) {
    return approvers;
  }
  return approvers.filter((item) =>
    formatApproverOptionLabel(item).toLowerCase().includes(trimmed)
  );
}

export function buildSoldLineFallbackUom(
  soldLine: NormalizedSalesInvoiceLine
): ProductUom {
  const uomCode = soldLine.uom_code?.trim() || 'UNIT';
  const conversion =
    soldLine.conversion_snapshot > 0 ? soldLine.conversion_snapshot : 1;

  return {
    product_uom_id: soldLine.product_uom_id,
    product_id: soldLine.product_id,
    uom_code: uomCode,
    display_name: uomCode,
    conversion_to_base: conversion,
    sale_unit_price: soldLine.unit_price_snapshot,
    is_base: conversion === 1,
    is_sellable: true,
    is_purchasable: false,
    is_active: true,
    updated_at: '',
  };
}

export function buildAllowedReturnUoms(
  soldLine: NormalizedSalesInvoiceLine,
  fetchedUoms?: readonly ProductUom[]
): ProductUom[] {
  const fallback = buildSoldLineFallbackUom(soldLine);
  const filtered = (fetchedUoms ?? []).filter(
    (uom) => uom.is_active || uom.product_uom_id === soldLine.product_uom_id
  );

  const hasSoldUom = filtered.some(
    (uom) => uom.product_uom_id === soldLine.product_uom_id
  );
  const combined = hasSoldUom ? filtered : [fallback, ...filtered];

  return [...combined].sort(
    (left, right) => right.conversion_to_base - left.conversion_to_base
  );
}

export function pickDefaultReturnUom(
  allowedUoms: readonly ProductUom[],
  soldLine: NormalizedSalesInvoiceLine,
  remainingReturnableBase: number
): ProductUom | undefined {
  const soldConversion =
    soldLine.conversion_snapshot > 0 ? soldLine.conversion_snapshot : 1;
  const soldUom = allowedUoms.find(
    (uom) => uom.product_uom_id === soldLine.product_uom_id
  );

  if (remainingReturnableBase >= soldConversion && soldUom) {
    return soldUom;
  }

  const fittingDescending = [...allowedUoms]
    .filter((uom) => uom.conversion_to_base <= remainingReturnableBase + 1e-9)
    .sort((left, right) => right.conversion_to_base - left.conversion_to_base);

  if (fittingDescending.length > 0) {
    return fittingDescending[0];
  }

  return soldUom ?? allowedUoms[allowedUoms.length - 1];
}

export function resolveBaseUomCode(
  allowedUoms: readonly ProductUom[],
  soldLine: NormalizedSalesInvoiceLine
): string {
  const baseUom = allowedUoms.find((uom) => uom.is_base);
  if (baseUom) {
    return baseUom.uom_code;
  }
  if (soldLine.conversion_snapshot === 1 && soldLine.uom_code?.trim()) {
    return soldLine.uom_code.trim();
  }
  return 'base units';
}

export function buildReturnUomSelectOptions(
  allowedUoms: readonly ProductUom[],
  baseUomCode: string
): SelectOption[] {
  return allowedUoms.map((uom) => {
    const conversionNote =
      uom.conversion_to_base === 1
        ? uom.display_name || 'Base unit'
        : `${formatQuantityValue(uom.conversion_to_base)} ${baseUomCode}`;
    const inactiveSuffix = uom.is_active ? '' : ' · Inactive';
    return {
      value: uom.product_uom_id,
      label: `${uom.uom_code} (${conversionNote})${inactiveSuffix}`,
    };
  });
}

export function formatReturnLinePreviewCaption(params: {
  soldLine: NormalizedSalesInvoiceLine;
  allowedUoms: readonly ProductUom[];
  selectedUomId: string;
  enteredQtyText: string;
  isSelected: boolean;
  remainingReturnableBase: number;
}): string {
  const {
    soldLine,
    allowedUoms,
    selectedUomId,
    enteredQtyText,
    isSelected,
    remainingReturnableBase,
  } = params;
  const baseCode = resolveBaseUomCode(allowedUoms, soldLine);
  const soldCode = soldLine.uom_code?.trim() || 'Unit';
  const soldText = `Sold: ${formatQuantityValue(soldLine.entered_qty)} ${soldCode} (${formatQuantityValue(soldLine.quantity_base)} ${baseCode})`;

  const parts = [soldText];
  if (remainingReturnableBase < soldLine.quantity_base - 1e-9) {
    parts.push(
      `Remaining: ${formatQuantityValue(remainingReturnableBase)} ${baseCode}`
    );
  }

  if (remainingReturnableBase <= 0) {
    parts.push('Fully returned');
    return parts.join(' · ');
  }

  if (!isSelected) {
    parts.push('Not selected');
    return parts.join(' · ');
  }

  const parsedQty = parsePositiveIntegerQuantity(enteredQtyText);
  const activeUom = allowedUoms.find(
    (uom) => uom.product_uom_id === selectedUomId
  );
  const activeCode = activeUom?.uom_code ?? soldCode;
  const activeConversion =
    activeUom?.conversion_to_base ??
    (soldLine.conversion_snapshot > 0 ? soldLine.conversion_snapshot : 1);

  if (parsedQty !== null) {
    const totalBase = roundQuantity(parsedQty * activeConversion);
    parts.push(
      `Returning: ${formatQuantityValue(parsedQty)} ${activeCode} (= ${formatQuantityValue(totalBase)} ${baseCode})`
    );
  } else {
    parts.push('Returning: —');
  }

  return parts.join(' · ');
}

export function computeLineReturnability(
  fields: readonly { invoice_line_id: string }[],
  invoiceLines: readonly NormalizedSalesInvoiceLine[],
  returnedBaseByLineId: ReadonlyMap<string, number>
): { remainingByIndex: number[]; returnableIndices: number[] } {
  const remainingByIndex = fields.map((field, index) => {
    const soldLine =
      invoiceLines.find(
        (candidate) => candidate.invoice_line_id === field.invoice_line_id
      ) ?? invoiceLines[index];
    if (!soldLine) {
      return 0;
    }
    const priorReturned =
      returnedBaseByLineId.get(soldLine.invoice_line_id) ?? 0;
    return Math.max(0, roundQuantity(soldLine.quantity_base - priorReturned));
  });
  const returnableIndices = remainingByIndex.flatMap((remaining, index) =>
    remaining > 0 ? [index] : []
  );
  return { remainingByIndex, returnableIndices };
}
