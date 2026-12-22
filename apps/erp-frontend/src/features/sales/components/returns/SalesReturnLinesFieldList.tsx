import { useEffect, useId, useMemo, useRef } from 'react';
import {
  useWatch,
  type Control,
  type FieldArrayWithId,
  type FieldErrors,
  type FieldNamesMarkedBoolean,
  type UseFormSetValue,
} from 'react-hook-form';
import { Alert } from '../../../../components/ui/Alert';
import type { NormalizedSalesInvoiceLine } from '../../../../types/api';
import type { SalesReturnFormValues } from '../../schemas/salesReturnSchema';
import { computeLineReturnability } from './returnDisplay';
import { SalesReturnLineRow } from './SalesReturnLineRow';

export interface SalesReturnLinesFieldListProps {
  fields: readonly FieldArrayWithId<SalesReturnFormValues, 'lines', 'id'>[];
  invoiceLines: readonly NormalizedSalesInvoiceLine[];
  returnedBaseByLineId: ReadonlyMap<string, number>;
  isLoadingReturned?: boolean;
  control: Control<SalesReturnFormValues>;
  setValue: UseFormSetValue<SalesReturnFormValues>;
  dirtyLines?: readonly (
    FieldNamesMarkedBoolean<SalesReturnFormValues['lines'][number]> | undefined
  )[];
  errors: FieldErrors<SalesReturnFormValues>;
  disabled: boolean;
  onToggleAll: (
    selected: boolean,
    returnableIndices: readonly number[]
  ) => void;
}

export function SalesReturnLinesFieldList({
  fields,
  invoiceLines,
  returnedBaseByLineId,
  isLoadingReturned = false,
  control,
  setValue,
  dirtyLines,
  errors,
  disabled,
  onToggleAll,
}: SalesReturnLinesFieldListProps) {
  const selectAllId = useId();
  const selectAllRef = useRef<HTMLInputElement>(null);
  const watchedLines = useWatch({ control, name: 'lines' });

  const { remainingByIndex, returnableIndices } = useMemo(
    () => computeLineReturnability(fields, invoiceLines, returnedBaseByLineId),
    [fields, invoiceLines, returnedBaseByLineId]
  );

  const selectedCount = returnableIndices.filter(
    (index) => watchedLines?.[index]?.selected === true
  ).length;
  const allSelected =
    returnableIndices.length > 0 && selectedCount === returnableIndices.length;
  const partiallySelected =
    selectedCount > 0 && selectedCount < returnableIndices.length;

  useEffect(() => {
    if (selectAllRef.current) {
      selectAllRef.current.indeterminate = partiallySelected;
    }
  }, [partiallySelected]);

  const linesRootError = errors.lines?.root?.message ?? errors.lines?.message;

  return (
    <div className="flex flex-col gap-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex items-center gap-3">
          <h3 className="text-card-title text-text">Return lines</h3>
          <span className="text-body-sm text-text-muted">
            {isLoadingReturned
              ? 'Checking prior returns...'
              : `${selectedCount} of ${returnableIndices.length} returnable selected`}
          </span>
        </div>
        <label
          htmlFor={selectAllId}
          className="text-body text-text flex cursor-pointer items-center gap-2 font-medium"
        >
          <input
            ref={selectAllRef}
            id={selectAllId}
            type="checkbox"
            checked={allSelected}
            disabled={disabled || returnableIndices.length === 0}
            onChange={(event) =>
              onToggleAll(event.target.checked, returnableIndices)
            }
            className="border-border-strong accent-primary focus:ring-primary/25 h-4 w-4 rounded-sm focus:ring-2"
          />
          <span>{allSelected ? 'Deselect all' : 'Select all'}</span>
        </label>
      </div>
      {linesRootError ? <Alert variant="danger">{linesRootError}</Alert> : null}
      <div className="flex flex-col gap-3">
        {fields.map((field, index) => {
          const soldLine =
            invoiceLines.find(
              (candidate) => candidate.invoice_line_id === field.invoice_line_id
            ) ?? invoiceLines[index];
          const dirtyEntry = dirtyLines?.[index];
          return (
            <SalesReturnLineRow
              key={field.id}
              index={index}
              soldLine={soldLine}
              remainingReturnableBase={remainingByIndex[index] ?? 0}
              isLoadingReturned={isLoadingReturned}
              control={control}
              setValue={setValue}
              dirtyUom={Boolean(dirtyEntry?.entered_uom_id)}
              dirtyQty={Boolean(dirtyEntry?.entered_qty)}
              dirtySelected={Boolean(dirtyEntry?.selected)}
              lineErrors={errors.lines?.[index]}
              disabled={disabled}
            />
          );
        })}
      </div>
    </div>
  );
}
