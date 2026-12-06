import { useMemo } from 'react';
import { Plus } from 'lucide-react';
import type { Control, FieldArrayWithId, FieldErrors } from 'react-hook-form';
import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import type { NormalizedSalesInvoiceLine } from '../../../../types/api';
import {
  MAX_RETURN_LINES,
  type SalesReturnFormValues,
} from '../../schemas/salesReturnSchema';
import { buildInvoiceLineOptions } from './returnDisplay';
import { SalesReturnLineRow } from './SalesReturnLineRow';

export interface SalesReturnLinesFieldListProps {
  fields: readonly FieldArrayWithId<SalesReturnFormValues, 'lines', 'id'>[];
  invoiceLines: readonly NormalizedSalesInvoiceLine[];
  control: Control<SalesReturnFormValues>;
  errors: FieldErrors<SalesReturnFormValues>;
  disabled: boolean;
  onAddLine: () => void;
  onRemoveLine: (index: number) => void;
}

export function SalesReturnLinesFieldList({
  fields,
  invoiceLines,
  control,
  errors,
  disabled,
  onAddLine,
  onRemoveLine,
}: SalesReturnLinesFieldListProps) {
  const lineOptions = useMemo(
    () => buildInvoiceLineOptions(invoiceLines),
    [invoiceLines]
  );
  const linesRootError = errors.lines?.root?.message ?? errors.lines?.message;

  return (
    <div className="flex flex-col gap-3">
      <div className="flex items-center justify-between gap-2">
        <h3 className="text-card-title text-text">Return lines</h3>
        <Button
          variant="secondary"
          disabled={disabled || fields.length >= MAX_RETURN_LINES}
          leadingIcon={<Plus className="h-4 w-4" aria-hidden="true" />}
          onClick={onAddLine}
        >
          Add return line
        </Button>
      </div>
      {linesRootError ? <Alert variant="danger">{linesRootError}</Alert> : null}
      <div className="flex flex-col gap-3">
        {fields.map((field, index) => (
          <SalesReturnLineRow
            key={field.id}
            index={index}
            totalLines={fields.length}
            invoiceLines={invoiceLines}
            lineOptions={lineOptions}
            control={control}
            lineErrors={errors.lines?.[index]}
            disabled={disabled}
            onRemove={onRemoveLine}
          />
        ))}
      </div>
    </div>
  );
}
