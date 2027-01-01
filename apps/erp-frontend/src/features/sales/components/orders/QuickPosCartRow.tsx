import { Trash2 } from 'lucide-react';
import { Badge } from '../../../../components/ui/Badge';
import { Button } from '../../../../components/ui/Button';
import { formatIsoDate } from '../../../../lib/dateUtils';
import type { CartItem } from '../../../../stores/cartStore';
import { useProductUomsQuery } from '../../../products';
import type { PosScanMetadata } from '../../hooks/usePosStagingQueue';
import {
  filterSellableProductUoms,
  formatCurrencyAmount,
} from '../../schemas/salesOrderSchema';
import { PosStagingRowStockStatus } from './PosStagingRowStockStatus';
import { QuickPosCartRowControls } from './QuickPosCartRowControls';

export interface QuickPosCartRowProps {
  item: CartItem;
  branchId: string;
  businessDate?: string;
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
  businessDate,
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

  const expiry = scanMetadata?.expiresOn;
  const expired = Boolean(expiry && businessDate && expiry <= businessDate);
  const removeLabel = `Remove ${item.productName}`;

  return (
    <li className="border-border bg-surface flex flex-col gap-2 rounded-md border p-3 tabular-nums">
      <div className="flex items-start justify-between gap-2">
        <div className="flex min-w-0 flex-col gap-1">
          <span
            title={item.productName}
            className="text-body text-text truncate font-semibold"
          >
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
            {expiry ? (
              <span role={expired ? 'alert' : undefined}>
                <Badge variant={expired ? 'danger' : 'info'}>
                  {expired ? 'Expired pack — do not dispense · ' : ''}
                  Exp {formatIsoDate(expiry, expiry)}
                </Badge>
              </span>
            ) : null}
          </div>
        </div>
        <Button
          variant="ghost"
          size="icon"
          disabled={disabled}
          aria-label={removeLabel}
          title={removeLabel}
          onClick={onRemove}
        >
          <Trash2 className="h-4 w-4" aria-hidden="true" />
        </Button>
      </div>

      <QuickPosCartRowControls
        item={item}
        currencyCode={currencyCode}
        sellableUoms={sellableUoms}
        uomOptions={uomOptions}
        lineTotal={lineTotal}
        disabled={disabled}
        onQuantityChange={onQuantityChange}
        onUomChange={onUomChange}
      />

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
