import { useWatch, type Control } from 'react-hook-form';
import type { NormalizedSalesInvoiceLine } from '../../../../types/api';
import { formatCurrencyAmount } from '../../../../lib/formatCurrencyAmount';
import {
  parsePositiveBaseQuantity,
  type SalesReturnFormValues,
} from '../../schemas/salesReturnSchema';

export interface ReturnEstimatedRefundBarProps {
  control: Control<SalesReturnFormValues>;
  invoiceLines: readonly NormalizedSalesInvoiceLine[];
  currencyCode: string;
}

function roundMoney2(value: number): number {
  const rounded = Math.round((value + Number.EPSILON) * 100) / 100;
  return Object.is(rounded, -0) ? 0 : rounded;
}

export function ReturnEstimatedRefundBar({
  control,
  invoiceLines,
  currencyCode,
}: ReturnEstimatedRefundBarProps) {
  const watchedLines = useWatch({ control, name: 'lines' }) ?? [];

  let selectedCount = 0;
  let estimatedTotal = 0;

  for (let index = 0; index < watchedLines.length; index += 1) {
    const line = watchedLines[index];
    if (!line?.selected) {
      continue;
    }
    selectedCount += 1;

    const soldLine =
      invoiceLines.find(
        (candidate) => candidate.invoice_line_id === line.invoice_line_id
      ) ?? invoiceLines[index];
    if (!soldLine || soldLine.quantity_base <= 0) {
      continue;
    }

    const enteredQty = parsePositiveBaseQuantity(line.entered_qty);
    if (enteredQty === null) {
      continue;
    }

    const conversion =
      line.conversion_to_base > 0
        ? line.conversion_to_base
        : soldLine.conversion_snapshot > 0
          ? soldLine.conversion_snapshot
          : 1;
    const returningBase = enteredQty * conversion;
    const unitEffectivePrice = soldLine.line_total / soldLine.quantity_base;
    estimatedTotal += roundMoney2(unitEffectivePrice * returningBase);
  }

  return (
    <div
      role="status"
      aria-live="polite"
      className="border-border bg-background/60 flex flex-wrap items-center justify-between gap-3 rounded-md border px-4 py-3 tabular-nums"
    >
      <div className="flex flex-col gap-0.5">
        <span className="text-caption text-text-secondary font-semibold uppercase">
          Estimated refund total
        </span>
        <span className="text-body-sm text-text-muted">
          {selectedCount === 0
            ? 'Select return lines to estimate the refund amount.'
            : `Proportional estimate across ${selectedCount} selected ${selectedCount === 1 ? 'line' : 'lines'}. Authoritative total is computed on submit.`}
        </span>
      </div>
      <span className="text-title text-text font-bold">
        {formatCurrencyAmount(roundMoney2(estimatedTotal), currencyCode)}
      </span>
    </div>
  );
}
