import { CreditCard, PauseCircle, ShoppingBag } from 'lucide-react';
import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import { Card } from '../../../../components/ui/Card';
import { EmptyState } from '../../../../components/ui/EmptyState';
import type { ErrorFeedback } from '../../../../lib/api/errorFormatting';
import type { CartItem, CartPreviewTotals } from '../../../../stores/cartStore';
import type { NormalizedSalesOrder } from '../../../../types/api';
import type { PosScanMetadata } from '../../hooks/usePosStagingQueue';
import { useSalesBusinessDate } from '../../hooks/useSalesBusinessDate';
import { PosKeyHint } from '../PosKeyHint';
import { QuickPosCartHeader } from './QuickPosCartHeader';
import { QuickPosCartRow } from './QuickPosCartRow';
import { QuickPosTotalsBox } from './QuickPosTotalsBox';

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

export function QuickPosCartPane(props: QuickPosCartPaneProps) {
  const { branchId, currencyCode, items, previewTotals, activeDraftOrder } =
    props;
  const { scanBadges, lineShortages, actionError, isBusy, isBranchActive } =
    props;
  const hasScannedExpiry = items.some((item) =>
    Boolean(scanBadges.get(item.productId)?.expiresOn)
  );
  const businessDate = useSalesBusinessDate(branchId, hasScannedExpiry);
  const canCheckout =
    isBranchActive &&
    !isBusy &&
    items.length > 0 &&
    !previewTotals.hasUnavailablePrices &&
    (previewTotals.grandTotal ?? 0) > 0;

  return (
    <Card className="min-w-0 shadow-sm xl:sticky xl:top-[80px]">
      <QuickPosCartHeader
        activeOrderNo={activeDraftOrder?.order_no}
        heldCount={props.heldCount}
        canClear={items.length > 0 || Boolean(activeDraftOrder)}
        isBusy={isBusy}
        onOpenHeldDrawer={props.onOpenHeldDrawer}
        onClear={props.onClear}
      />
      <div className="flex flex-col gap-3.5 p-4">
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
                businessDate={businessDate}
                currencyCode={currencyCode}
                scanMetadata={scanBadges.get(item.productId)}
                shortageError={lineShortages.get(index)}
                disabled={isBusy || !isBranchActive}
                onQuantityChange={(qty) =>
                  props.onQuantityChange(item.productId, item.productUomId, qty)
                }
                onUomChange={(nextItem) =>
                  props.onUomChange(item.productId, item.productUomId, nextItem)
                }
                onRemove={() =>
                  props.onRemove(item.productId, item.productUomId)
                }
              />
            ))}
          </ul>
        )}
        <QuickPosTotalsBox
          previewTotals={previewTotals}
          currencyCode={currencyCode}
        />
        <div className="flex flex-col gap-2 sm:flex-row">
          <Button
            variant="secondary"
            className="sm:flex-1"
            disabled={items.length === 0 || isBusy || !isBranchActive}
            leadingIcon={<PauseCircle className="h-4 w-4" aria-hidden="true" />}
            onClick={props.onHoldSale}
          >
            Hold Sale
          </Button>
          <Button
            variant="primary"
            className="sm:flex-[2]"
            disabled={!canCheckout}
            isLoading={isBusy}
            leadingIcon={<CreditCard className="h-4 w-4" aria-hidden="true" />}
            onClick={props.onPayAndPrint}
          >
            <span>Pay &amp; Print</span>{' '}
            <PosKeyHint tone="on-primary" wrapParensForSr>
              F2
            </PosKeyHint>
          </Button>
        </div>
      </div>
    </Card>
  );
}
