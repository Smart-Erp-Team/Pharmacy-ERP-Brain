import { CreditCard, PauseCircle, ShoppingBag } from 'lucide-react';
import { Alert } from '../../../../components/ui/Alert';
import { Badge } from '../../../../components/ui/Badge';
import { Button } from '../../../../components/ui/Button';
import { Card } from '../../../../components/ui/Card';
import { EmptyState } from '../../../../components/ui/EmptyState';
import type { ErrorFeedback } from '../../../../lib/api/errorFormatting';
import type { CartItem, CartPreviewTotals } from '../../../../stores/cartStore';
import type { NormalizedSalesOrder } from '../../../../types/api';
import type { PosScanMetadata } from '../../hooks/usePosStagingQueue';
import { formatCurrencyAmount } from '../../schemas/salesOrderSchema';
import { QuickPosCartRow } from './QuickPosCartRow';

export interface QuickPosCartPaneProps {
  branchId: string;
  currencyCode: string;
  items: readonly CartItem[];
  previewTotals: CartPreviewTotals;
  activeDraftOrder: NormalizedSalesOrder | null;
  heldCount: number;
  scanBadges: ReadonlyMap<string, PosScanMetadata>;
  lineShortages: ReadonlyMap<number, string>;
  actionError: ErrorFeedback | null;
  isBusy: boolean;
  isBranchActive: boolean;
  onQuantityChange: (productId: string, uomId: string, qty: number) => void;
  onUomChange: (
    productId: string,
    oldUomId: string,
    nextItem: CartItem
  ) => void;
  onRemove: (productId: string, uomId: string) => void;
  onOpenHeldDrawer: () => void;
  onHoldSale: () => void;
  onClear: () => void;
  onPayAndPrint: () => void;
}

export function QuickPosCartPane({
  branchId,
  currencyCode,
  items,
  previewTotals,
  activeDraftOrder,
  heldCount,
  scanBadges,
  lineShortages,
  actionError,
  isBusy,
  isBranchActive,
  onQuantityChange,
  onUomChange,
  onRemove,
  onOpenHeldDrawer,
  onHoldSale,
  onClear,
  onPayAndPrint,
}: QuickPosCartPaneProps) {
  const canCheckout =
    isBranchActive &&
    !isBusy &&
    items.length > 0 &&
    !previewTotals.hasUnavailablePrices &&
    (previewTotals.grandTotal ?? 0) > 0;

  return (
    <Card className="flex min-w-0 flex-col gap-3 p-4 xl:sticky xl:top-[80px]">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex items-center gap-2">
          <h2 className="text-title text-text font-bold">Active Sale</h2>
          {activeDraftOrder ? (
            <Badge variant="warning">{activeDraftOrder.order_no}</Badge>
          ) : null}
        </div>
        <div className="flex items-center gap-2">
          <Button variant="secondary" size="sm" onClick={onOpenHeldDrawer}>
            Held Sales ({heldCount})
          </Button>
          {items.length > 0 || activeDraftOrder ? (
            <Button
              variant="ghost"
              size="sm"
              disabled={isBusy}
              onClick={onClear}
            >
              Clear
            </Button>
          ) : null}
        </div>
      </div>

      {!isBranchActive ? (
        <Alert variant="warning" title="Branch is inactive">
          Sales are paused until this branch is reactivated.
        </Alert>
      ) : null}

      {actionError ? (
        <Alert
          variant="danger"
          title={actionError.title ?? 'Action needed'}
          supportRef={actionError.supportRef}
        >
          {actionError.message}
        </Alert>
      ) : null}

      {items.length === 0 ? (
        <EmptyState
          icon={<ShoppingBag className="h-5 w-5" aria-hidden="true" />}
          title="Cart is empty"
          description="Scan a barcode or click Add on any medicine to start a sale."
        />
      ) : (
        <ul
          aria-label="Active sale items"
          className="flex max-h-[42vh] flex-col gap-2 overflow-y-auto pr-0.5"
        >
          {items.map((item, index) => (
            <QuickPosCartRow
              key={`${item.productId}:${item.productUomId}`}
              item={item}
              branchId={branchId}
              currencyCode={currencyCode}
              scanMetadata={scanBadges.get(item.productId)}
              shortageError={lineShortages.get(index)}
              disabled={isBusy || !isBranchActive}
              onQuantityChange={(qty) =>
                onQuantityChange(item.productId, item.productUomId, qty)
              }
              onUomChange={(nextItem) =>
                onUomChange(item.productId, item.productUomId, nextItem)
              }
              onRemove={() => onRemove(item.productId, item.productUomId)}
            />
          ))}
        </ul>
      )}

      <div className="border-border bg-background/50 flex flex-col gap-1.5 rounded-md border p-3 text-sm tabular-nums">
        <div className="flex items-center justify-between">
          <span className="text-text-secondary">Subtotal</span>
          <span>
            {formatCurrencyAmount(previewTotals.subtotal, currencyCode)}
          </span>
        </div>
        <div className="flex items-center justify-between">
          <span className="text-text-secondary">Tax</span>
          <span>
            {formatCurrencyAmount(previewTotals.taxTotal, currencyCode)}
          </span>
        </div>
        <div className="border-border flex items-center justify-between border-t pt-2">
          <span className="text-text font-semibold">Total</span>
          <span className="text-title text-text font-bold">
            {formatCurrencyAmount(previewTotals.grandTotal, currencyCode)}
          </span>
        </div>
      </div>

      <div className="flex flex-col gap-2 sm:flex-row">
        <Button
          variant="secondary"
          className="sm:flex-1"
          disabled={items.length === 0 || isBusy || !isBranchActive}
          leadingIcon={<PauseCircle className="h-4 w-4" aria-hidden="true" />}
          onClick={onHoldSale}
        >
          Hold Sale
        </Button>
        <Button
          variant="primary"
          className="sm:flex-[2]"
          disabled={!canCheckout}
          isLoading={isBusy}
          leadingIcon={<CreditCard className="h-4 w-4" aria-hidden="true" />}
          onClick={onPayAndPrint}
        >
          Pay &amp; Print (F2)
        </Button>
      </div>
    </Card>
  );
}
