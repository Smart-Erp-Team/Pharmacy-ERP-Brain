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
  submitIntent?: 'draft' | 'checkout';
  canSubmit: boolean;
  onSubmit: FormEventHandler<HTMLFormElement>;
  onSaveDraft?: () => void;
  onCreateAndCheckout?: () => void;
  onClearCart: () => void;
  onQuantityChange: (line: SalesOrderLineFormValues, rawValue: string) => void;
  onRemoveLine: (index: number, line: SalesOrderLineFormValues) => void;
}

function roundMoney2(value: number): number {
  const rounded = Math.round((value + Number.EPSILON) * 100) / 100;
  return Object.is(rounded, -0) ? 0 : rounded;
}

function computeCartTotalsPreview(lines: readonly SalesOrderLineFormValues[]): {
  subtotal: number | null;
  tax: number | null;
  total: number | null;
} {
  if (lines.length === 0) {
    return { subtotal: 0, tax: 0, total: 0 };
  }
  let subtotal = 0;
  let tax = 0;
  let hasAllTaxRates = true;

  for (const line of lines) {
    const unitPrice = line.unit_price_preview ?? null;
    if (unitPrice === null) {
      return { subtotal: null, tax: null, total: null };
    }
    const qty = parsePositiveNumber(line.entered_qty);
    if (qty === null) continue;
    const lineSubtotal = roundMoney2(qty * unitPrice);
    subtotal += lineSubtotal;
    if (
      typeof line.tax_rate_preview === 'number' &&
      Number.isFinite(line.tax_rate_preview)
    ) {
      tax += roundMoney2(lineSubtotal * line.tax_rate_preview);
    } else {
      hasAllTaxRates = false;
    }
  }

  const roundedSubtotal = roundMoney2(subtotal);
  if (!hasAllTaxRates) {
    return { subtotal: roundedSubtotal, tax: null, total: null };
  }
  const roundedTax = roundMoney2(tax);
  return {
    subtotal: roundedSubtotal,
    tax: roundedTax,
    total: roundMoney2(roundedSubtotal + roundedTax),
  };
}

export function PosCartFormCard({
  control,
  fields,
  errors,
  register,
  submitError,
  currencyCode,
  pending,
  submitIntent = 'draft',
  canSubmit,
  onSubmit,
  onSaveDraft,
  onCreateAndCheckout,
  onClearCart,
  onQuantityChange,
  onRemoveLine,
}: PosCartFormCardProps) {
  const watchedLines = useWatch({ control, name: 'lines' }) ?? [];
  const totals = computeCartTotalsPreview(watchedLines);
  const linesError =
    errors.lines?.root?.message ??
    (!Array.isArray(errors.lines) ? errors.lines?.message : undefined);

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
          submitErrorTitle={submitError?.title ?? 'Could not save draft'}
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
          estimatedSubtotal={totals.subtotal}
          estimatedTax={totals.tax}
          estimatedTotal={totals.total}
          currencyCode={currencyCode}
          isSubmitting={pending}
          submitIntent={submitIntent}
          canSubmit={canSubmit}
          onSaveDraft={onSaveDraft}
          onCreateAndCheckout={onCreateAndCheckout}
        />
      </form>
    </Card>
  );
}
