import { Button } from '../../../components/ui/Button';
import type { AdjustmentsTxnType } from '../../../types/api';

export interface AdjustmentFormFooterProps {
  readonly transactionType: AdjustmentsTxnType;
  readonly isDirty: boolean;
  readonly reversesTxnId: string;
  readonly isSubmittingForm: boolean;
  readonly isResolvingBarcode: boolean;
  readonly onReset: () => void;
}

export function AdjustmentFormFooter({
  transactionType,
  isDirty,
  reversesTxnId,
  isSubmittingForm,
  isResolvingBarcode,
  onReset,
}: AdjustmentFormFooterProps) {
  const isReversal = transactionType === 'REVERSAL';

  return (
    <div className="border-border flex flex-wrap items-center justify-between gap-2 border-t pt-4">
      {isDirty ? (
        <span className="text-body-sm text-warning font-medium">
          Unsaved changes — switching tabs or branches will discard this entry.
        </span>
      ) : (
        <span />
      )}
      <div className="flex items-center gap-2">
        <Button
          variant="secondary"
          disabled={isSubmittingForm || (!isDirty && !reversesTxnId)}
          onClick={onReset}
        >
          Reset
        </Button>
        <Button
          type="submit"
          variant={isReversal ? 'danger' : 'primary'}
          disabled={isSubmittingForm || isResolvingBarcode}
          isLoading={isSubmittingForm}
        >
          {isReversal ? 'Undo stock entry' : 'Save Stock Update'}
        </Button>
      </div>
    </div>
  );
}
