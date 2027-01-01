import type { ChangeEvent } from 'react';
import { Minus, Plus } from 'lucide-react';
import { Button } from '../../../../components/ui/Button';
import { Input } from '../../../../components/ui/Input';
import { Select, type SelectOption } from '../../../../components/ui/Select';

export interface PosStagingQueueRowControlsProps {
  productName: string;
  selectedUomId: string;
  uomOptions: readonly SelectOption[];
  quantityInput: string;
  isQtyValid: boolean;
  canDecrement: boolean;
  unitPriceFormatted: string;
  lineTotalFormatted: string;
  onUomChange: (event: ChangeEvent<HTMLSelectElement>) => void;
  onQtyChange: (event: ChangeEvent<HTMLInputElement>) => void;
  onBlurQty: () => void;
  onDec: () => void;
  onInc: () => void;
}

export function PosStagingQueueRowControls({
  productName,
  selectedUomId,
  uomOptions,
  quantityInput,
  isQtyValid,
  canDecrement,
  unitPriceFormatted,
  lineTotalFormatted,
  onUomChange,
  onQtyChange,
  onBlurQty,
  onDec,
  onInc,
}: PosStagingQueueRowControlsProps) {
  return (
    <div className="flex flex-wrap items-start gap-3">
      <div className="max-w-[280px] min-w-[200px] flex-1">
        <Select
          label={`Sellable unit for ${productName}`}
          value={selectedUomId}
          options={uomOptions}
          onChange={onUomChange}
        />
      </div>
      <div className="flex items-start gap-1 pt-6">
        <Button
          variant="secondary"
          size="icon-md"
          aria-label={`Decrease quantity for ${productName}`}
          title={`Decrease quantity for ${productName}`}
          disabled={!canDecrement}
          onClick={onDec}
        >
          <Minus className="h-3.5 w-3.5" aria-hidden="true" />
        </Button>
        <div className="w-20">
          <Input
            aria-label={`Quantity for ${productName}`}
            type="number"
            inputMode="decimal"
            min="0.0001"
            step="any"
            className="text-center tabular-nums"
            value={quantityInput}
            error={isQtyValid ? undefined : 'Qty > 0 (max 4dp)'}
            onChange={onQtyChange}
            onBlur={onBlurQty}
          />
        </div>
        <Button
          variant="secondary"
          size="icon-md"
          aria-label={`Increase quantity for ${productName}`}
          title={`Increase quantity for ${productName}`}
          onClick={onInc}
        >
          <Plus className="h-3.5 w-3.5" aria-hidden="true" />
        </Button>
      </div>
      <div className="flex min-w-[150px] flex-col items-end pt-6">
        <span className="text-caption text-text-muted">
          Unit: {unitPriceFormatted}
        </span>
        <span className="text-body text-text font-semibold">
          Est: {lineTotalFormatted}
        </span>
      </div>
    </div>
  );
}
