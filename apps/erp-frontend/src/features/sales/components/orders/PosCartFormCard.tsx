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
import type { ErrorFeedback } from '../../../../lib/api/errorFormatting';
import type {
  SalesOrderLineFormValues,
  SalesOrderLinesFormValues,
} from '../../schemas/salesOrderSchema';
import { OrderFormAlerts } from './OrderFormAlerts';
import { PosCartLinesTable } from './PosCartLinesTable';
import { PosCartSummaryFooter } from './PosCartSummaryFooter';
import { computeCartTotalsPreview } from './posCartTotals';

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
    <Card className="shadow-sm">
      <CardHeader
        title="POS Draft Cart"
        description="Preview estimates only — authoritative prices and taxes are calculated by the server on Save Draft."
        action={
          fields.length > 0 ? (
            <Button
              variant="ghost"
              size="sm"
              disabled={pending}
              onClick={onClearCart}
            >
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
