import { useCallback, useEffect, useRef } from 'react';
import { useSearchParams } from 'react-router-dom';
import { useQuickPosController } from '../../hooks/useQuickPosController';
import { useSalesOrdersQuery } from '../../hooks/useSalesOrders';
import { isEditableKeyboardTarget } from '../../schemas/checkoutSchema';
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
  const [searchParams, setSearchParams] = useSearchParams();
  const searchInputRef = useRef<HTMLInputElement | null>(null);
  const resumeOrderId = searchParams.get('resume')?.trim() || null;

  const focusSearch = useCallback(() => {
    searchInputRef.current?.focus();
  }, []);

  const onResumeConsumed = useCallback(() => {
    setSearchParams(
      (prev) => {
        if (!prev.has('resume')) return prev;
        const next = new URLSearchParams(prev);
        next.delete('resume');
        return next;
      },
      { replace: true }
    );
  }, [setSearchParams]);

  const pos = useQuickPosController({
    userId,
    organizationId,
    branchId,
    isBranchActive,
    resumeOrderId,
    onResumeConsumed,
    focusSearch,
  });

  const heldCountQuery = useSalesOrdersQuery(
    {
      branch_id: branchId || undefined,
      status: 'DRAFT',
      page: 1,
      page_size: 1,
    },
    { enabled: Boolean(branchId) }
  );
  const heldCount = heldCountQuery.data?.total_count ?? 0;

  // F2 hotkey opens Pay & Print when cart is ready (respects editable inputs).
  const canOpenPayment =
    isBranchActive &&
    !pos.isBusy &&
    pos.items.length > 0 &&
    !pos.previewTotals.hasUnavailablePrices &&
    (pos.previewTotals.grandTotal ?? 0) > 0 &&
    !pos.isPaymentOpen &&
    !pos.isHeldDrawerOpen &&
    !pos.isClearModalOpen;

  const { setIsPaymentOpen } = pos;
  useEffect(() => {
    if (!canOpenPayment) return undefined;
    const handleKeyDown = (event: KeyboardEvent) => {
      if (
        event.key !== 'F2' ||
        event.ctrlKey ||
        event.altKey ||
        event.metaKey
      ) {
        return;
      }
      if (
        isEditableKeyboardTarget(event.target) ||
        isEditableKeyboardTarget(document.activeElement)
      ) {
        return;
      }
      event.preventDefault();
      setIsPaymentOpen(true);
    };
    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [canOpenPayment, setIsPaymentOpen]);

  return (
    <div className="grid grid-cols-1 items-start gap-5 xl:grid-cols-[minmax(0,3fr)_minmax(340px,2fr)]">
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
        onPayAndPrint={() => pos.setIsPaymentOpen(true)}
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
