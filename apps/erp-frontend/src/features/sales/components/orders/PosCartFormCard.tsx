import { type ErrorFeedback } from '../../../../lib/api/errorFormatting';
import type { FormEventHandler } from 'react';
import type {
  FieldArrayWithId,
  FieldErrors,
  UseFormRegister,
} from 'react-hook-form';
import { Button } from '../../../../components/ui/Button';
import { Card, CardHeader } from '../../../../components/ui/Card';
import type {
  SalesOrderLineFormValues,
  SalesOrderLinesFormValues,
} from '../../schemas/salesOrderSchema';
import { OrderFormAlerts } from './OrderFormAlerts';
import { PosCartLinesTable } from './PosCartLinesTable';
import { PosCartSummaryFooter } from './PosCartSummaryFooter';

export interface PosCartFormCardProps {
  fields: readonly FieldArrayWithId<SalesOrderLinesFormValues, 'lines', 'id'>[];
  watchedLines: readonly SalesOrderLineFormValues[];
  errors: FieldErrors<SalesOrderLinesFormValues>;
  register: UseFormRegister<SalesOrderLinesFormValues>;
  submitError: ErrorFeedback | null;
  lineCount: number;
  estimatedSubtotal: number | null;
  pending: boolean;
  canSubmit: boolean;
  onSubmit: FormEventHandler<HTMLFormElement>;
  onClearCart: () => void;
  onQuantityChange: (line: SalesOrderLineFormValues, rawValue: string) => void;
  onRemoveLine: (index: number, line: SalesOrderLineFormValues) => void;
}

export function PosCartFormCard({
  fields,
  watchedLines,
  errors,
  register,
  submitError,
  lineCount,
  estimatedSubtotal,
  pending,
  canSubmit,
  onSubmit,
  onClearCart,
  onQuantityChange,
  onRemoveLine,
}: PosCartFormCardProps) {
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
          emptyTitle="POS cart is empty"
          emptyDescription="Search the catalog above and add at least one product line to create a draft sales order."
          onQuantityChange={onQuantityChange}
          onRemoveLine={onRemoveLine}
        />
        <PosCartSummaryFooter
          lineCount={lineCount}
          estimatedSubtotal={estimatedSubtotal}
          isSubmitting={pending}
          canSubmit={canSubmit}
        />
      </form>
    </Card>
  );
}
