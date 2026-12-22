import { type ErrorFeedback } from '../../../../lib/api/errorFormatting';
import type { FormEventHandler } from 'react';
import {
  useWatch,
  type Control,
  type FieldArrayWithId,
  type FieldErrors,
  type UseFormRegister,
} from 'react-hook-form';
import { Button } from '../../../../components/ui/Button';
import { Card, CardHeader } from '../../../../components/ui/Card';
import {
  parsePositiveNumber,
  type SalesOrderLineFormValues,
  type SalesOrderLinesFormValues,
} from '../../schemas/salesOrderSchema';
import { OrderFormAlerts } from './OrderFormAlerts';
import { PosCartLinesTable } from './PosCartLinesTable';
import { PosCartSummaryFooter } from './PosCartSummaryFooter';

export interface PosCartFormCardProps {
  control: Control<SalesOrderLinesFormValues>;
  fields: readonly FieldArrayWithId<SalesOrderLinesFormValues, 'lines', 'id'>[];
  errors: FieldErrors<SalesOrderLinesFormValues>;
  register: UseFormRegister<SalesOrderLinesFormValues>;
  submitError: ErrorFeedback | null;
  currencyCode?: string;
  pending: boolean;
  canSubmit: boolean;
  onSubmit: FormEventHandler<HTMLFormElement>;
  onClearCart: () => void;
  onQuantityChange: (line: SalesOrderLineFormValues, rawValue: string) => void;
  onRemoveLine: (index: number, line: SalesOrderLineFormValues) => void;
}

function roundMoney2(value: number): number {
  const rounded = Math.round((value + Number.EPSILON) * 100) / 100;
  return Object.is(rounded, -0) ? 0 : rounded;
}

function computeEstimatedSubtotal(
  lines: readonly SalesOrderLineFormValues[]
): number | null {
  if (lines.length === 0) return 0;
  let total = 0;
  for (const line of lines) {
    const unitPrice = line.unit_price_preview ?? null;
    if (unitPrice === null) return null;
    const qty = parsePositiveNumber(line.entered_qty);
    if (qty === null) continue;
    total += roundMoney2(qty * unitPrice);
  }
  return roundMoney2(total);
}

export function PosCartFormCard({
  control,
  fields,
  errors,
  register,
  submitError,
  currencyCode,
  pending,
  canSubmit,
  onSubmit,
  onClearCart,
  onQuantityChange,
  onRemoveLine,
}: PosCartFormCardProps) {
  const watchedLines = useWatch({ control, name: 'lines' }) ?? [];
  const estimatedSubtotal = computeEstimatedSubtotal(watchedLines);
  const linesError =
    errors.lines && !Array.isArray(errors.lines)
      ? errors.lines.message
      : undefined;

  return (
    <Card>
      <CardHeader
        title="POS Draft Cart"
        description="Preview estimates only — authoritative prices and taxes are calculated by the server on Save Draft."
        action={
          fields.length > 0 ? (
            <Button variant="ghost" disabled={pending} onClick={onClearCart}>
              Clear cart
            </Button>
          ) : undefined
        }
      />
      <form onSubmit={onSubmit} noValidate>
        <OrderFormAlerts
          submitErrorTitle="Could not save draft"
          submitError={submitError}
          linesError={linesError}
        />
        <PosCartLinesTable
          fields={fields}
          watchedLines={watchedLines}
          errors={errors}
          register={register}
          currencyCode={currencyCode}
          emptyTitle="POS cart is empty"
          emptyDescription="Search the catalog above and add at least one product line to create a draft sales order."
          onQuantityChange={onQuantityChange}
          onRemoveLine={onRemoveLine}
        />
        <PosCartSummaryFooter
          lineCount={fields.length}
          estimatedSubtotal={estimatedSubtotal}
          currencyCode={currencyCode}
          isSubmitting={pending}
          canSubmit={canSubmit}
        />
      </form>
    </Card>
  );
}
