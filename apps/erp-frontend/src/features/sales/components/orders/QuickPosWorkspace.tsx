import { useQuickPosWorkspace } from '../../hooks/useQuickPosWorkspace';
import { QuickPosCheckoutModal } from '../checkout/QuickPosCheckoutModal';
import { HeldSalesDrawer } from './HeldSalesDrawer';
import { QuickPosCartPane } from './QuickPosCartPane';
import { QuickPosCatalogPane } from './QuickPosCatalogPane';
import { QuickPosClearModal } from './QuickPosClearModal';

export interface QuickPosWorkspaceProps {
  userId: string;
  organizationId: string | null;
  branchId: string;
  currencyCode?: string;
  isBranchActive: boolean;
  buildInvoiceDetailPath: (id: string) => string;
}

export function QuickPosWorkspace({
  userId,
  organizationId,
  branchId,
  currencyCode = 'EGP',
  isBranchActive,
  buildInvoiceDetailPath,
}: QuickPosWorkspaceProps) {
  const { pos, searchInputRef, heldCount, openPayment } = useQuickPosWorkspace({
    userId,
    organizationId,
    branchId,
    isBranchActive,
  });

  return (
    <div className="grid grid-cols-1 items-start gap-6 xl:grid-cols-[minmax(0,3fr)_minmax(360px,2fr)]">
      <QuickPosCatalogPane
        branchId={branchId}
        scannerEnabled={pos.scannerEnabled}
        searchInputRef={searchInputRef}
        onAddProduct={pos.addProductToCart}
      />

      <QuickPosCartPane
        branchId={branchId}
        currencyCode={currencyCode}
        items={pos.items}
        previewTotals={pos.previewTotals}
        activeDraftOrder={pos.activeDraftOrder}
        heldCount={heldCount}
        scanBadges={pos.scanBadges}
        lineShortages={pos.lineShortages}
        actionError={pos.actionError}
        isBusy={pos.isBusy || pos.isResolvingProduct}
        isBranchActive={isBranchActive}
        onQuantityChange={(productId, uomId, qty) => {
          pos.clearShortages();
          pos.updateQuantity(productId, uomId, qty);
        }}
        onUomChange={(productId, oldUomId, nextItem) => {
          pos.clearShortages();
          pos.replaceItemUom(productId, oldUomId, nextItem);
        }}
        onRemove={pos.removeItem}
        onOpenHeldDrawer={() => pos.setIsHeldDrawerOpen(true)}
        onHoldSale={() => void pos.holdCurrentSale()}
        onClear={pos.handleRequestClear}
        onPayAndPrint={openPayment}
      />

      {pos.isPaymentOpen ? (
        <QuickPosCheckoutModal
          branchId={branchId}
          currencyCode={currencyCode}
          items={pos.items}
          previewTotals={pos.previewTotals}
          activeDraftOrder={pos.activeDraftOrder}
          buildInvoiceDetailPath={buildInvoiceDetailPath}
          createOrSyncDraft={pos.createOrSyncDraft}
          onCheckoutSuccess={pos.handleCheckoutSuccess}
          onOutOfStock={(errors, message) => {
            pos.setLineShortages(errors);
            pos.setActionError({
              title: 'Insufficient sellable stock',
              message:
                message ??
                'Insufficient stock. Adjust quantities and try again.',
            });
          }}
          onClose={() => pos.setIsPaymentOpen(false)}
          onNewSale={pos.startNewSale}
        />
      ) : null}

      <HeldSalesDrawer
        open={pos.isHeldDrawerOpen}
        branchId={branchId}
        isBusy={pos.isBusy}
        onClose={() => pos.setIsHeldDrawerOpen(false)}
        onResume={(orderId) => void pos.resumeHeldOrder(orderId)}
      />

      {pos.activeDraftOrder ? (
        <QuickPosClearModal
          open={pos.isClearModalOpen}
          orderNo={pos.activeDraftOrder.order_no}
          isBusy={pos.isBusy}
          onClose={() => pos.setIsClearModalOpen(false)}
          onKeepHeld={pos.handleKeepHeldAndClear}
          onCancelHeld={() => void pos.handleCancelHeldAndClear()}
        />
      ) : null}
    </div>
  );
}
