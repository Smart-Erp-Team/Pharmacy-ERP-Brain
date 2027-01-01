import { useId, useMemo } from 'react';
import {
  Controller,
  useWatch,
  type Control,
  type FieldErrors,
  type UseFormSetValue,
} from 'react-hook-form';
import type {
  NormalizedSalesInvoiceLine,
  ReturnDisposition,
} from '../../../../types/api';
import { useReturnLineUoms } from '../../hooks/useSalesReturnSubmission';
import type {
  SalesReturnFormValues,
  SalesReturnLineFormValues,
} from '../../schemas/salesReturnSchema';
import {
  buildReturnUomSelectOptions,
  formatReturnLinePreviewCaption,
} from './returnDisplay';
import { ReturnLineControlsGrid } from './ReturnLineControlsGrid';

export interface SalesReturnLineRowProps {
  index: number;
  soldLine: NormalizedSalesInvoiceLine | undefined;
  remainingReturnableBase: number;
  isLoadingReturned?: boolean;
  control: Control<SalesReturnFormValues>;
  setValue: UseFormSetValue<SalesReturnFormValues>;
  dirtyUom?: boolean;
  dirtyQty?: boolean;
  dirtySelected?: boolean;
  lineErrors?: FieldErrors<SalesReturnLineFormValues>;
  disabled: boolean;
}

export function SalesReturnLineRow({
  index,
  soldLine,
  remainingReturnableBase,
  isLoadingReturned = false,
  control,
  setValue,
  dirtyUom,
  dirtyQty,
  dirtySelected,
  lineErrors,
  disabled,
}: SalesReturnLineRowProps) {
  const checkboxId = useId();
  const [isSelected, selectedUomId, enteredQtyText, selectedDisposition] =
    useWatch({
      control,
      name: [
        `lines.${index}.selected`,
        `lines.${index}.entered_uom_id`,
        `lines.${index}.entered_qty`,
        `lines.${index}.disposition`,
      ],
    });

  const { allowedUoms, baseUomCode, uomsUnavailable } = useReturnLineUoms({
    index,
    soldLine,
    remainingReturnableBase,
    setValue,
    dirtyUom,
    dirtyQty,
    dirtySelected,
  });
  const uomOptions = useMemo(
    () => buildReturnUomSelectOptions(allowedUoms, baseUomCode),
    [allowedUoms, baseUomCode]
  );

  const isReturnable = remainingReturnableBase > 0;
  const activeDisposition: ReturnDisposition = selectedDisposition ?? 'RESTOCK';
  const productLabel =
    soldLine?.product_name ?? soldLine?.product_sku ?? `Line ${index + 1}`;
  const previewCaption = soldLine
    ? formatReturnLinePreviewCaption({
        soldLine,
        allowedUoms,
        selectedUomId: selectedUomId ?? soldLine.product_uom_id,
        enteredQtyText: enteredQtyText ?? '',
        isSelected: Boolean(isSelected),
        remainingReturnableBase,
      })
    : '';

  return (
    <div
      role="group"
      aria-label={`Return line ${index + 1}`}
      className="border-border bg-background/50 flex flex-col gap-3 rounded-md border p-4"
    >
      <label
        htmlFor={checkboxId}
        className="flex cursor-pointer items-start gap-2.5"
      >
        <Controller
          control={control}
          name={`lines.${index}.selected`}
          render={({ field }) => (
            <input
              id={checkboxId}
              type="checkbox"
              checked={field.value}
              disabled={disabled || !isReturnable}
              onBlur={field.onBlur}
              onChange={(event) => field.onChange(event.target.checked)}
              className="border-border-strong accent-primary focus:ring-primary/25 mt-0.5 h-4 w-4 rounded-sm focus:ring-2"
            />
          )}
        />
        <span className="flex flex-col gap-0.5">
          <span className="text-body text-text font-semibold">
            {productLabel}
          </span>
          {previewCaption ? (
            <span className="text-body-sm text-text-secondary">
              {previewCaption}
              {isLoadingReturned ? ' · Checking prior returns...' : ''}
            </span>
          ) : null}
        </span>
      </label>

      {lineErrors?.invoice_line_id?.message ? (
        <p role="alert" className="text-body-sm text-danger font-medium">
          {lineErrors.invoice_line_id.message}
        </p>
      ) : null}

      <ReturnLineControlsGrid
        index={index}
        control={control}
        setValue={setValue}
        allowedUoms={allowedUoms}
        uomOptions={uomOptions}
        uomsUnavailable={uomsUnavailable}
        activeDisposition={activeDisposition}
        isSelected={Boolean(isSelected)}
        controlsDisabled={disabled || !isReturnable || !isSelected}
        lineErrors={lineErrors}
      />
    </div>
  );
}
