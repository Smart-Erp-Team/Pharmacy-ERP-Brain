import { Trash2 } from 'lucide-react';
import {
  Controller,
  useWatch,
  type Control,
  type FieldErrors,
} from 'react-hook-form';
import { Button } from '../../../../components/ui/Button';
import { Input } from '../../../../components/ui/Input';
import { Select, type SelectOption } from '../../../../components/ui/Select';
import type {
  NormalizedSalesInvoiceLine,
  ReturnDisposition,
} from '../../../../types/api';
import {
  RETURN_DISPOSITION_DESCRIPTIONS,
  RETURN_DISPOSITION_OPTIONS,
  type SalesReturnFormValues,
  type SalesReturnLineFormValues,
} from '../../schemas/salesReturnSchema';
import {
  formatQuantityValue,
  formatSoldLineDetailCaption,
} from './returnDisplay';

export interface SalesReturnLineRowProps {
  index: number;
  totalLines: number;
  invoiceLines: readonly NormalizedSalesInvoiceLine[];
  lineOptions: readonly SelectOption[];
  control: Control<SalesReturnFormValues>;
  lineErrors?: FieldErrors<SalesReturnLineFormValues>;
  disabled: boolean;
  onRemove: (index: number) => void;
}

const DISPOSITION_OPTIONS: readonly SelectOption[] =
  RETURN_DISPOSITION_OPTIONS.map(({ value, label }) => ({ value, label }));

export function SalesReturnLineRow({
  index,
  totalLines,
  invoiceLines,
  lineOptions,
  control,
  lineErrors,
  disabled,
  onRemove,
}: SalesReturnLineRowProps) {
  const [selectedLineId, selectedDisposition] = useWatch({
    control,
    name: [`lines.${index}.invoice_line_id`, `lines.${index}.disposition`],
  });
  const matchedLine = invoiceLines.find(
    (line) => line.invoice_line_id === selectedLineId
  );
  const activeDisposition: ReturnDisposition = selectedDisposition ?? 'RESTOCK';
  const qtyHint = matchedLine
    ? `Enter quantity_base in base units (sold: ${formatQuantityValue(matchedLine.quantity_base)} base units).`
    : 'Enter return quantity in base units.';

  return (
    <div
      role="group"
      aria-label={`Return line ${index + 1}`}
      className="border-border bg-background/50 flex flex-col gap-3 rounded-md border p-4"
    >
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex flex-col gap-0.5">
          <span className="text-body text-text font-semibold">
            Return line {index + 1}
          </span>
          {matchedLine ? (
            <span className="text-body-sm text-text-secondary">
              {formatSoldLineDetailCaption(matchedLine)}
            </span>
          ) : null}
        </div>
        <Button
          variant="ghost"
          disabled={disabled || totalLines <= 1}
          aria-label={`Remove return line ${index + 1}`}
          leadingIcon={<Trash2 className="h-4 w-4" aria-hidden="true" />}
          onClick={() => onRemove(index)}
        >
          Remove
        </Button>
      </div>

      <div className="grid grid-cols-1 gap-3 md:grid-cols-3">
        <Controller
          control={control}
          name={`lines.${index}.invoice_line_id`}
          render={({ field }) => (
            <Select
              label="Invoice line"
              name={field.name}
              options={lineOptions}
              value={field.value}
              disabled={disabled}
              onBlur={field.onBlur}
              onChange={(event) => field.onChange(event.target.value)}
              error={lineErrors?.invoice_line_id?.message}
            />
          )}
        />
        <Controller
          control={control}
          name={`lines.${index}.quantity_base`}
          render={({ field }) => (
            <Input
              label="Quantity (base units)"
              type="number"
              inputMode="decimal"
              step="any"
              min="0"
              placeholder="Enter base units"
              required
              disabled={disabled}
              hint={qtyHint}
              error={lineErrors?.quantity_base?.message}
              {...field}
            />
          )}
        />
        <Controller
          control={control}
          name={`lines.${index}.disposition`}
          render={({ field }) => (
            <Select
              label="Disposition"
              name={field.name}
              options={DISPOSITION_OPTIONS}
              value={field.value}
              disabled={disabled}
              onBlur={field.onBlur}
              onChange={(event) => field.onChange(event.target.value)}
              hint={RETURN_DISPOSITION_DESCRIPTIONS[activeDisposition]}
              error={lineErrors?.disposition?.message}
            />
          )}
        />
      </div>
    </div>
  );
}
