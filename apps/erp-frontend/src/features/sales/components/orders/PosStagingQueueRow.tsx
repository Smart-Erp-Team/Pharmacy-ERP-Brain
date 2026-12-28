import { Minus, Plus, X } from 'lucide-react';
import { Alert } from '../../../../components/ui/Alert';
import { Badge } from '../../../../components/ui/Badge';
import { Button } from '../../../../components/ui/Button';
import { Input } from '../../../../components/ui/Input';
import { Select } from '../../../../components/ui/Select';
import { Skeleton } from '../../../../components/ui/Skeleton';
import { PosStagingRowStockStatus } from './PosStagingRowStockStatus';
import {
  useStagingRowController,
  type PosStagedQueueItem,
  type PosStagingQueueActions,
} from '../../hooks/usePosStagingQueue';
import {
  parsePositiveNumber,
  type PickedCatalogLineInput,
} from '../../schemas/salesOrderSchema';
export interface PosStagingQueueRowProps {
  item: PosStagedQueueItem;
  branchId?: string;
  businessDate: string;
  currencyCode?: string;
  actions: PosStagingQueueActions;
  onCommitRow: (queueItemId: string, line: PickedCatalogLineInput) => void;
}
export function PosStagingQueueRow(props: PosStagingQueueRowProps) {
  const row = useStagingRowController(props);
  const selectedUom = props.item.sellableUoms.find(
    (uom) => uom.product_uom_id === row.selectedUomId
  );
  const parsedQty = parsePositiveNumber(row.quantityInput);
  const stockProps = {
    branchId: props.branchId ?? '',
    productId: row.product.product_id,
    fallbackBaseUom: row.product.base_uom_code,
  };
  const expiry = props.item.scanMetadata?.expiresOn;
  const expired = expiry && expiry <= props.businessDate;
  const badge = row.scanBadge && (
    <span role={expired ? 'alert' : undefined}>
      <Badge className="wrap-anywhere" variant={expired ? 'danger' : 'info'}>
        {expired ? 'Expired pack — do not dispense · ' : ''}
        {row.scanBadge}
      </Badge>
    </span>
  );
  const removeBtn = (
    <Button
      variant="ghost"
      aria-label={`Remove ${row.product.name} from queue`}
      onClick={row.onRemove}
    >
      <X className="h-4 w-4" aria-hidden="true" />
    </Button>
  );
  if (row.isPending) {
    return (
      <li className="border-border bg-surface min-h-14 rounded-md border p-3">
        {badge}
        {row.showSkeleton && (
          <div role="status" aria-label="Loading product units">
            <Skeleton className="h-9 w-full" />
          </div>
        )}
        <PosStagingRowStockStatus
          mode="warning"
          {...stockProps}
          enteredQty={parsedQty}
          conversionToBase={selectedUom?.conversion_to_base ?? 1}
        />
      </li>
    );
  }
  if (row.alert) {
    return (
      <li className="border-border bg-surface rounded-md border p-3">
        {badge}
        <Alert
          variant={row.alert.variant}
          title={row.alert.title}
          supportRef={row.alert.supportRef}
        >
          <div className="flex flex-wrap items-center justify-between gap-2">
            <span>{row.alert.message}</span>
            <div className="flex items-center gap-2">
              {row.alert.canRetry ? (
                <Button variant="secondary" onClick={row.refetch}>
                  Retry
                </Button>
              ) : null}
              {removeBtn}
            </div>
          </div>
        </Alert>
        <PosStagingRowStockStatus
          mode="warning"
          {...stockProps}
          enteredQty={parsedQty}
          conversionToBase={selectedUom?.conversion_to_base ?? 1}
        />
      </li>
    );
  }
  return (
    <li className="border-border bg-surface flex flex-col gap-2.5 rounded-md border p-3 tabular-nums">
      <div className="flex flex-wrap items-start justify-between gap-2">
        <div className="flex min-w-0 flex-col gap-1">
          <div className="flex flex-wrap items-center gap-2">
            <span className="text-body text-text font-semibold">
              {row.product.name}
            </span>
            <PosStagingRowStockStatus mode="badge" {...stockProps} />
            {badge}
          </div>
          <span className="text-caption text-text-muted">
            SKU: {row.product.sku}
          </span>
        </div>
        <div className="flex items-center gap-1.5">
          <Button
            variant="secondary"
            disabled={!row.vm.pickedLine}
            onClick={row.onCommit}
          >
            + Add
          </Button>
          {removeBtn}
        </div>
      </div>
      <div className="flex flex-wrap items-end gap-3">
        <div className="max-w-[280px] min-w-[200px] flex-1">
          <Select
            label={`Sellable unit for ${row.product.name}`}
            value={row.selectedUomId}
            options={row.vm.uomOptions}
            onChange={row.onUomChange}
          />
        </div>
        <div className="flex items-end gap-1">
          <Button
            variant="secondary"
            aria-label={`Decrease quantity for ${row.product.name}`}
            disabled={!row.canDecrement}
            onClick={row.onDec}
          >
            <Minus className="h-3.5 w-3.5" aria-hidden="true" />
          </Button>
          <div className="w-20">
            <Input
              aria-label={`Quantity for ${row.product.name}`}
              type="number"
              inputMode="decimal"
              min="0.0001"
              step="any"
              value={row.quantityInput}
              error={row.vm.isQtyValid ? undefined : 'Qty > 0 (max 4dp)'}
              onChange={row.onQtyChange}
              onBlur={row.onBlurQty}
            />
          </div>
          <Button
            variant="secondary"
            aria-label={`Increase quantity for ${row.product.name}`}
            onClick={row.onInc}
          >
            <Plus className="h-3.5 w-3.5" aria-hidden="true" />
          </Button>
        </div>
        <div className="flex min-w-[150px] flex-col items-end">
          <span className="text-caption text-text-muted">
            Unit: {row.vm.unitPriceFormatted}
          </span>
          <span className="text-body text-text font-semibold">
            Est: {row.vm.lineTotalFormatted}
          </span>
        </div>
      </div>
      <PosStagingRowStockStatus
        mode="warning"
        {...stockProps}
        enteredQty={parsedQty}
        conversionToBase={selectedUom?.conversion_to_base ?? 1}
      />
    </li>
  );
}
