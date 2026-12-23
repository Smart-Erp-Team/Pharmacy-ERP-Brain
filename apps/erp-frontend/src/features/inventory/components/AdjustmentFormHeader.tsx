import { Controller, type Control, type FieldErrors } from 'react-hook-form';
import { Select, type SelectOption } from '../../../components/ui/Select';
import { Textarea } from '../../../components/ui/Textarea';
import { getInventoryTxnTypeLabel } from '../../../lib/formatters/enumLabels';
import type { AdjustmentsTxnType, InventoryTxn } from '../../../types/api';
import type { InventoryAdjustmentFormValues } from '../schemas/inventoryAdjustmentSchema';
import { AdjustmentReasonField } from './AdjustmentReasonField';
import {
  AdjustmentTaskSelector,
  type AdjustmentTaskMode,
  type CountCorrectionDirection,
} from './AdjustmentTaskSelector';

export interface AdjustmentFormHeaderProps {
  transactionType: AdjustmentsTxnType;
  taskMode: AdjustmentTaskMode;
  isOpeningStock: boolean;
  countDirection: CountCorrectionDirection;
  reversesTxnId: string;
  disabled: boolean;
  reversibleTransactions: readonly InventoryTxn[];
  control: Control<InventoryAdjustmentFormValues>;
  errors: FieldErrors<InventoryAdjustmentFormValues>;
  onSelectTask: (mode: AdjustmentTaskMode) => void;
  onToggleOpeningStock: (checked: boolean) => void;
  onSelectCountDirection: (direction: CountCorrectionDirection) => void;
  onExitReversal: () => void;
  onReasonChoiceChange: (nextChoice: string) => void;
  onReversalTargetChange: (nextTxnId: string) => void;
}

export function AdjustmentFormHeader({
  transactionType,
  taskMode,
  isOpeningStock,
  countDirection,
  reversesTxnId,
  disabled,
  reversibleTransactions,
  control,
  errors,
  onSelectTask,
  onToggleOpeningStock,
  onSelectCountDirection,
  onExitReversal,
  onReasonChoiceChange,
  onReversalTargetChange,
}: AdjustmentFormHeaderProps) {
  const reversalOptions: SelectOption[] = [
    { value: '', label: 'Select entry to undo...' },
    ...reversibleTransactions.map((txn) => ({
      value: txn.inventory_txn_id,
      label: `${txn.transaction_no} · ${getInventoryTxnTypeLabel(txn.transaction_type)}${txn.reason_code ? ` (${txn.reason_code})` : ''}`,
    })),
  ];

  return (
    <div className="flex flex-col gap-4">
      <AdjustmentTaskSelector
        transactionType={transactionType}
        taskMode={taskMode}
        isOpeningStock={isOpeningStock}
        countDirection={countDirection}
        disabled={disabled}
        onSelectTask={onSelectTask}
        onToggleOpeningStock={onToggleOpeningStock}
        onSelectCountDirection={onSelectCountDirection}
        onExitReversal={onExitReversal}
      />

      {transactionType === 'REVERSAL' ? (
        <Select
          autoFocus
          label="Entry to undo"
          name="reverses_inventory_txn_id"
          options={reversalOptions}
          value={reversesTxnId}
          onChange={(event) => onReversalTargetChange(event.target.value)}
          disabled={disabled}
          hint="Only unreversed manual stock entries can be undone."
          error={errors.reverses_inventory_txn_id?.message}
        />
      ) : null}

      <div className="grid grid-cols-1 gap-4 md:grid-cols-2">
        <AdjustmentReasonField
          transactionType={transactionType}
          taskMode={taskMode}
          disabled={disabled}
          control={control}
          errors={errors}
          onReasonChoiceChange={onReasonChoiceChange}
        />

        <Controller
          name="note"
          control={control}
          render={({ field }) => (
            <Textarea
              label="Note (optional)"
              name={field.name}
              placeholder="Add any helpful context..."
              maxLength={500}
              rows={2}
              value={field.value}
              onBlur={field.onBlur}
              onChange={(event) => field.onChange(event.target.value)}
              disabled={disabled}
              error={errors.note?.message}
            />
          )}
        />
      </div>
    </div>
  );
}
