import { X } from 'lucide-react';
import { Alert } from '../../../../components/ui/Alert';
import { Badge } from '../../../../components/ui/Badge';
import { Button } from '../../../../components/ui/Button';
import { Skeleton } from '../../../../components/ui/Skeleton';
import {
  useStagingRowController,
  type PosStagedQueueItem,
  type PosStagingQueueActions,
} from '../../hooks/usePosStagingQueue';
import {
  parsePositiveNumber,
  type PickedCatalogLineInput,
} from '../../schemas/salesOrderSchema';
import { PosStagingQueueRowControls } from './PosStagingQueueRowControls';
import { PosStagingRowStockStatus } from './PosStagingRowStockStatus';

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
  const removeLabel = `Remove ${row.product.name} from queue`;
  const removeBtn = (
    <Button
      variant="ghost"
      size="icon"
      aria-label={removeLabel}
      title={removeLabel}
      onClick={row.onRemove}
    >
      <X className="h-4 w-4" aria-hidden="true" />
    </Button>
  );

  const stockWarning = (
    <PosStagingRowStockStatus
      mode="warning"
      {...stockProps}
      enteredQty={parsedQty}
      conversionToBase={selectedUom?.conversion_to_base ?? 1}
    />
  );

  if (row.isPending) {
    return (
      <li className="border-border bg-surface min-h-14 rounded-md border p-3">
        {badge}
        {row.showSkeleton && (
          <div
            role="status"
            aria-busy="true"
            aria-label="Loading product units"
          >
            <Skeleton className="h-9 w-full" />
          </div>
        )}
        {stockWarning}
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
        {stockWarning}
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
      <PosStagingQueueRowControls
        productName={row.product.name}
        selectedUomId={row.selectedUomId}
        uomOptions={row.vm.uomOptions}
        quantityInput={row.quantityInput}
        isQtyValid={row.vm.isQtyValid}
        canDecrement={row.canDecrement}
        unitPriceFormatted={row.vm.unitPriceFormatted}
        lineTotalFormatted={row.vm.lineTotalFormatted}
        onUomChange={row.onUomChange}
        onQtyChange={row.onQtyChange}
        onBlurQty={row.onBlurQty}
        onDec={row.onDec}
        onInc={row.onInc}
      />
      {stockWarning}
    </li>
  );
}
