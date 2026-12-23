import { Minus, Plus, Trash2 } from 'lucide-react';
import { Badge } from '../../../../components/ui/Badge';
import { Button } from '../../../../components/ui/Button';
import { Input } from '../../../../components/ui/Input';
import { Select } from '../../../../components/ui/Select';
import type { CartItem } from '../../../../stores/cartStore';
import { useProductUomsQuery } from '../../../products';
import type { PosScanMetadata } from '../../hooks/usePosStagingQueue';
import {
  filterSellableProductUoms,
  formatCurrencyAmount,
  parsePositiveNumber,
  roundQuantity4,
} from '../../schemas/salesOrderSchema';
import { PosStagingRowStockStatus } from './PosStagingRowStockStatus';

export interface QuickPosCartRowProps {
  item: CartItem;
  branchId: string;
  currencyCode: string;
  scanMetadata?: PosScanMetadata;
  shortageError?: string;
  disabled?: boolean;
  onQuantityChange: (qty: number) => void;
  onUomChange: (nextItem: CartItem) => void;
  onRemove: () => void;
}

export function QuickPosCartRow({
  item,
  branchId,
  currencyCode,
  scanMetadata,
  shortageError,
  disabled = false,
  onQuantityChange,
  onUomChange,
  onRemove,
}: QuickPosCartRowProps) {
  const uomsQuery = useProductUomsQuery(
    item.productId,
    { include_inactive: false },
    { enabled: Boolean(item.productId) }
  );
  const sellableUoms = uomsQuery.data
    ? filterSellableProductUoms(uomsQuery.data)
    : [];
  const activeUom = sellableUoms.find(
    (uom) => uom.product_uom_id === item.productUomId
  );
  const lineTotal =
    item.unitPrice !== null
      ? Math.round((item.quantity * item.unitPrice + Number.EPSILON) * 100) /
        100
      : null;

  const uomOptions =
    sellableUoms.length > 0
      ? sellableUoms.map((uom) => ({
          value: uom.product_uom_id,
          label: `${uom.display_name} (${formatCurrencyAmount(uom.sale_unit_price, currencyCode, 'unit')})`,
        }))
      : [{ value: item.productUomId, label: item.uomName || 'Unit' }];

  return (
    <li className="border-border bg-surface flex flex-col gap-2 rounded-md border p-3 tabular-nums">
      <div className="flex items-start justify-between gap-2">
        <div className="flex min-w-0 flex-col gap-1">
          <span className="text-body text-text truncate font-semibold">
            {item.productName}
          </span>
          <div className="flex flex-wrap items-center gap-1.5">
            <PosStagingRowStockStatus
              mode="badge"
              branchId={branchId}
              productId={item.productId}
              fallbackBaseUom={item.uomName || 'unit'}
              conversionToBase={activeUom?.conversion_to_base ?? 1}
              displayUnitCode={activeUom?.uom_code || item.uomName || undefined}
            />
            {scanMetadata?.expiresOn ? (
              <Badge variant="info">Exp {scanMetadata.expiresOn}</Badge>
            ) : null}
          </div>
        </div>
        <Button
          variant="ghost"
          size="icon"
          disabled={disabled}
          aria-label={`Remove ${item.productName}`}
          onClick={onRemove}
        >
          <Trash2 className="h-4 w-4" aria-hidden="true" />
        </Button>
      </div>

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
            size="icon"
            disabled={disabled || item.quantity <= 1}
            aria-label={`Decrease quantity for ${item.productName}`}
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
            size="icon"
            disabled={disabled}
            aria-label={`Increase quantity for ${item.productName}`}
            onClick={() => onQuantityChange(roundQuantity4(item.quantity + 1))}
          >
            <Plus className="h-3.5 w-3.5" aria-hidden="true" />
          </Button>
        </div>

        <span className="text-body text-text min-w-[78px] text-right font-semibold">
          {formatCurrencyAmount(lineTotal, currencyCode)}
        </span>
      </div>

      <PosStagingRowStockStatus
        mode="warning"
        branchId={branchId}
        productId={item.productId}
        fallbackBaseUom={item.uomName || 'unit'}
        enteredQty={item.quantity}
        conversionToBase={activeUom?.conversion_to_base ?? 1}
        displayUnitCode={activeUom?.uom_code || item.uomName || undefined}
      />

      {shortageError ? (
        <p role="alert" className="text-caption text-danger font-medium">
          {shortageError}
        </p>
      ) : null}
    </li>
  );
}
