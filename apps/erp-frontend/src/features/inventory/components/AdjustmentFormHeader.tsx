import { Controller, type Control, type FieldErrors } from 'react-hook-form';
import { Select, type SelectOption } from '../../../components/ui/Select';
import { Textarea } from '../../../components/ui/Textarea';
import type { AdjustmentsTxnType, InventoryTxn } from '../../../types/api';
import { isAdjustmentTxnType } from '../hooks/useAdjustmentForm';
import type { InventoryAdjustmentFormValues } from '../schemas/inventoryAdjustmentSchema';
import { AdjustmentReasonField } from './AdjustmentReasonField';

const TRANSACTION_TYPE_OPTIONS: readonly SelectOption[] = [
  { value: 'OPENING_BALANCE', label: 'Opening balance (OPENING_BALANCE)' },
  { value: 'ADJUSTMENT_IN', label: 'Adjustment in (ADJUSTMENT_IN)' },
  { value: 'ADJUSTMENT_OUT', label: 'Adjustment out (ADJUSTMENT_OUT)' },
  { value: 'REVERSAL', label: 'Reversal (REVERSAL)' },
];

export interface AdjustmentFormHeaderProps {
  transactionType: AdjustmentsTxnType;
  reversesTxnId: string;
  disabled: boolean;
  reversibleTransactions: readonly InventoryTxn[];
  control: Control<InventoryAdjustmentFormValues>;
  errors: FieldErrors<InventoryAdjustmentFormValues>;
  onTransactionTypeChange: (nextType: AdjustmentsTxnType) => void;
  onReasonChoiceChange: (nextChoice: string) => void;
  onReversalTargetChange: (nextTxnId: string) => void;
}

export function AdjustmentFormHeader({
  transactionType,
  reversesTxnId,
  disabled,
  reversibleTransactions,
  control,
  errors,
  onTransactionTypeChange,
  onReasonChoiceChange,
  onReversalTargetChange,
}: AdjustmentFormHeaderProps) {
  const reversalOptions: SelectOption[] = [
    { value: '', label: 'Select posted transaction...' },
    ...reversibleTransactions.map((txn) => ({
      value: txn.inventory_txn_id,
      label: `${txn.transaction_no} · ${txn.transaction_type}${txn.reason_code ? ` (${txn.reason_code})` : ''}`,
    })),
  ];

  return (
    <div className="grid grid-cols-1 gap-4 md:grid-cols-2">
      <Select
        label="Transaction type"
        name="transaction_type"
        options={TRANSACTION_TYPE_OPTIONS}
        value={transactionType}
        onChange={(event) => {
          const candidate = event.target.value;
          if (isAdjustmentTxnType(candidate)) {
            onTransactionTypeChange(candidate);
          }
        }}
        disabled={disabled}
        error={errors.transaction_type?.message}
      />

      <AdjustmentReasonField
        transactionType={transactionType}
        disabled={disabled}
        control={control}
        errors={errors}
        onReasonChoiceChange={onReasonChoiceChange}
      />

      {transactionType === 'REVERSAL' ? (
        <div className="md:col-span-2">
          <Select
            autoFocus
            label="Original transaction to reverse"
            name="reverses_inventory_txn_id"
            options={reversalOptions}
            value={reversesTxnId}
            onChange={(event) => onReversalTargetChange(event.target.value)}
            disabled={disabled}
            hint="Showing eligible posted manual adjustments (opening balances and stock adjustments). Open older entries in the ledger to reverse them."
            error={errors.reverses_inventory_txn_id?.message}
          />
        </div>
      ) : null}

      <div className="md:col-span-2">
        <Controller
          name="note"
          control={control}
          render={({ field }) => (
            <Textarea
              label="Note"
              name={field.name}
              placeholder="Optional audit note (up to 500 characters)"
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
