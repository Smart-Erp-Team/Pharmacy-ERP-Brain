import { Minus, Plus } from 'lucide-react';
import { Button } from '../../../../components/ui/Button';
import { Input } from '../../../../components/ui/Input';
import { Select, type SelectOption } from '../../../../components/ui/Select';
import type { CartItem } from '../../../../stores/cartStore';
import type { ProductUom } from '../../../products';
import {
  formatCurrencyAmount,
  parsePositiveNumber,
  roundQuantity4,
} from '../../schemas/salesOrderSchema';

export interface QuickPosCartRowControlsProps {
  item: CartItem;
  currencyCode: string;
  sellableUoms: readonly ProductUom[];
  uomOptions: readonly SelectOption[];
  lineTotal: number | null;
  disabled: boolean;
  onQuantityChange: (qty: number) => void;
  onUomChange: (nextItem: CartItem) => void;
}

export function QuickPosCartRowControls({
  item,
  currencyCode,
  sellableUoms,
  uomOptions,
  lineTotal,
  disabled,
  onQuantityChange,
  onUomChange,
}: QuickPosCartRowControlsProps) {
  const decLabel = `Decrease quantity for ${item.productName}`;
  const incLabel = `Increase quantity for ${item.productName}`;

  return (
    <div className="flex flex-wrap items-center justify-between gap-2">
      <div className="min-w-[140px] flex-1">
        <Select
          aria-label={`Unit for ${item.productName}`}
          value={item.productUomId}
          options={uomOptions}
          disabled={disabled || sellableUoms.length <= 1}
          onChange={(event) => {
            const nextUom = sellableUoms.find(
              (uom) => uom.product_uom_id === event.target.value
            );
            if (!nextUom || nextUom.sale_unit_price === null) return;
            onUomChange({
              ...item,
              productUomId: nextUom.product_uom_id,
              uomName: nextUom.uom_code,
              unitPrice: nextUom.sale_unit_price,
            });
          }}
        />
      </div>

      <div className="flex items-center gap-1">
        <Button
          variant="secondary"
          size="icon-md"
          disabled={disabled || item.quantity <= 1}
          aria-label={decLabel}
          title={decLabel}
          onClick={() =>
            onQuantityChange(Math.max(1, roundQuantity4(item.quantity - 1)))
          }
        >
          <Minus className="h-3.5 w-3.5" aria-hidden="true" />
        </Button>
        <div className="w-16">
          <Input
            aria-label={`Quantity for ${item.productName}`}
            type="number"
            inputMode="decimal"
            min="0.0001"
            step="any"
            disabled={disabled}
            className="text-center tabular-nums"
            value={String(item.quantity)}
            onChange={(event) => {
              const parsed = parsePositiveNumber(event.target.value);
              if (parsed !== null) {
                onQuantityChange(parsed);
              }
            }}
          />
        </div>
        <Button
          variant="secondary"
          size="icon-md"
          disabled={disabled}
          aria-label={incLabel}
          title={incLabel}
          onClick={() => onQuantityChange(roundQuantity4(item.quantity + 1))}
        >
          <Plus className="h-3.5 w-3.5" aria-hidden="true" />
        </Button>
      </div>

      <span className="text-body text-text min-w-[78px] text-right font-semibold">
        {formatCurrencyAmount(lineTotal, currencyCode)}
      </span>
    </div>
  );
}
