import {
  Controller,
  useWatch,
  type Control,
  type FieldErrors,
} from 'react-hook-form';
import { Input } from '../../../components/ui/Input';
import { Select } from '../../../components/ui/Select';
import type { AdjustmentsTxnType } from '../../../types/api';
import {
  ADJUSTMENT_REASON_CODE_MAX_LENGTH,
  ADJUSTMENT_REASON_OTHER,
  getAdjustmentReasonSelectOptions,
  WRITE_OFF_REASON_VALUES,
  type InventoryAdjustmentFormValues,
} from '../schemas/inventoryAdjustmentSchema';
import type { AdjustmentTaskMode } from './AdjustmentTaskSelector';

export interface AdjustmentReasonFieldProps {
  transactionType: AdjustmentsTxnType;
  taskMode?: AdjustmentTaskMode;
  disabled: boolean;
  control: Control<InventoryAdjustmentFormValues>;
  errors: FieldErrors<InventoryAdjustmentFormValues>;
  onReasonChoiceChange: (nextChoice: string) => void;
}

export function AdjustmentReasonField({
  transactionType,
  taskMode,
  disabled,
  control,
  errors,
  onReasonChoiceChange,
}: AdjustmentReasonFieldProps) {
  const [reasonChoice, customReason] = useWatch({
    control,
    name: ['reason_code', 'custom_reason'],
  });
  const isOtherReason = reasonChoice === ADJUSTMENT_REASON_OTHER;
  const customReasonLength = (customReason ?? '').length;
  const baseOptions = getAdjustmentReasonSelectOptions(transactionType);
  const reasonOptions =
    taskMode === 'write_off' && transactionType === 'ADJUSTMENT_OUT'
      ? baseOptions.filter(
          (option) =>
            option.value === '' || WRITE_OFF_REASON_VALUES.has(option.value)
        )
      : baseOptions;

  return (
    <div className="flex flex-col gap-2">
      <Controller
        name="reason_code"
        control={control}
        render={({ field }) => (
          <Select
            label="Reason"
            name={field.name}
            options={reasonOptions}
            value={field.value}
            onBlur={field.onBlur}
            onChange={(event) => onReasonChoiceChange(event.target.value)}
            disabled={disabled}
            hint={
              transactionType === 'REVERSAL'
                ? 'Optional when undoing an entry.'
                : 'Choose a reason or select Other.'
            }
            error={errors.reason_code?.message}
          />
        )}
      />
      {isOtherReason ? (
        <div className="flex flex-col gap-1">
          <Controller
            name="custom_reason"
            control={control}
            render={({ field }) => (
              <Input
                label="Custom reason"
                name={field.name}
                placeholder="Describe the reason..."
                maxLength={ADJUSTMENT_REASON_CODE_MAX_LENGTH}
                required
                value={field.value ?? ''}
                onBlur={field.onBlur}
                onChange={(event) => field.onChange(event.target.value)}
                disabled={disabled}
                error={errors.custom_reason?.message}
              />
            )}
          />
          <span
            aria-live="polite"
            className="text-caption text-text-muted text-right tabular-nums"
          >
            {customReasonLength}/{ADJUSTMENT_REASON_CODE_MAX_LENGTH}
          </span>
        </div>
      ) : null}
    </div>
  );
}
