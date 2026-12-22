import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Select } from '../../../components/ui/Select';
import { formatApiErrorMessage } from '../../../lib/api/errorFormatting';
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
        label="Existing batch / lot"
        options={options}
        value={selectedValue}
        disabled={props.disabled || summaryQuery.isLoading}
        hint={
          summaryQuery.isLoading
            ? 'Loading existing stock lots...'
            : props.transactionType === 'ADJUSTMENT_OUT'
              ? 'Showing stocked lots (on-hand > 0) for this branch.'
              : 'Choose an existing lot to auto-fill details, or enter a new batch.'
        }
        onChange={(event) => handleLotChange(event.target.value)}
      />
      {summaryQuery.isError ? (
        <Alert variant="danger">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <span>
              {formatApiErrorMessage(
                summaryQuery.error,
                'Could not load existing stock lots.'
              )}
            </span>
            <Button
              type="button"
              variant="secondary"
              onClick={() => void summaryQuery.refetch()}
            >
              Retry
            </Button>
          </div>
        </Alert>
      ) : null}
      {exceedsOnHand && selectedLot && requestedBase !== null ? (
        <Alert variant="warning" title="Quantity exceeds lot on-hand balance">
          Requested {formatQuantity(requestedBase)} {baseUom} exceeds available
          on-hand balance ({formatQuantity(selectedLot.on_hand_qty_base)}{' '}
          {baseUom}) for {selectedLot.batch_number} at{' '}
          {selectedLot.location_code}. Reduce quantity before submitting.
        </Alert>
      ) : null}
    </div>
  );
}
