import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Select } from '../../../components/ui/Select';
import { queryErrorFeedback } from '../../../lib/api/errorFormatting';
import { formatQuantity } from '../../../lib/formatCurrencyAmount';
import {
  useAdjustmentExistingLots,
  type UseAdjustmentExistingLotsOptions,
} from '../hooks/useAdjustmentExistingLots';

export type AdjustmentExistingLotPickerProps = UseAdjustmentExistingLotsOptions;

export function AdjustmentExistingLotPicker(
  props: AdjustmentExistingLotPickerProps
) {
  const {
    isEnabled,
    summaryQuery,
    options,
    selectedValue,
    selectedLot,
    requestedBase,
    exceedsOnHand,
    baseUom,
    handleLotChange,
  } = useAdjustmentExistingLots(props);

  if (!isEnabled) {
    return null;
  }

  return (
    <div className="flex flex-col gap-2">
      <Select
        label="Existing batch"
        options={options}
        value={selectedValue}
        disabled={props.disabled || summaryQuery.isLoading}
        hint={
          summaryQuery.isLoading
            ? 'Loading existing batches...'
            : props.transactionType === 'ADJUSTMENT_OUT'
              ? 'Showing batches currently in stock.'
              : 'Pick an existing batch to fill its details, or enter a new one below.'
        }
        onChange={(event) => handleLotChange(event.target.value)}
      />
      {summaryQuery.isError
        ? (() => {
            const feedback = queryErrorFeedback(summaryQuery.error, {
              fallbackTitle: 'Could not load existing stock lots',
              fallbackMessage: 'Could not load existing stock lots.',
            });
            return (
              <Alert
                variant="danger"
                title={feedback.title}
                supportRef={feedback.supportRef}
              >
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <span>{feedback.message}</span>
                  {feedback.isRetryable ? (
                    <Button
                      type="button"
                      variant="secondary"
                      isLoading={summaryQuery.isFetching}
                      onClick={() => void summaryQuery.refetch()}
                    >
                      Retry
                    </Button>
                  ) : null}
                </div>
              </Alert>
            );
          })()
        : null}
      {exceedsOnHand && selectedLot && requestedBase !== null ? (
        <Alert variant="warning" title="Quantity exceeds batch stock">
          Requested {formatQuantity(requestedBase)} {baseUom} is more than what
          is on hand ({formatQuantity(selectedLot.on_hand_qty_base)} {baseUom})
          for {selectedLot.batch_number} at {selectedLot.location_code}. Reduce
          the quantity before saving.
        </Alert>
      ) : null}
    </div>
  );
}
