import { useCallback, useState } from 'react';
import type { ErpRuntimeMode, SalesOrder } from '../../../../types/api';
import { Alert } from '../../../../components/ui/Alert';
import { EMPTY_LINE_SHORTAGES } from '../../schemas/checkoutSchema';
import type { RepricingSummary } from '../../schemas/salesOrderSchema';
import { CancelOrderModal } from '../orders/CancelOrderModal';
import { OrderDetailSummaryCard } from '../orders/OrderDetailSummaryCard';
import { OrderLinesEditor } from '../orders/OrderLinesEditor';
import { OrderLinesReadOnlyTable } from '../orders/OrderLinesReadOnlyTable';
import { OrderRepricingAlert } from '../orders/OrderRepricingAlert';
import { OrderCheckoutSection } from './OrderCheckoutSection';

export interface OrderCheckoutWorkspaceProps {
  order: SalesOrder;
  branchLabel: string;
  runtime: ErpRuntimeMode | null;
  canWrite: boolean;
  isBranchActive?: boolean;
  autoOpenCheckout?: boolean;
  buildInvoiceDetailPath: (id: string) => string;
  onRefetchOrder: () => void;
}

export function OrderCheckoutWorkspace({
  order,
  branchLabel,
  runtime,
  canWrite,
  isBranchActive = true,
  autoOpenCheckout = false,
  buildInvoiceDetailPath,
  onRefetchOrder,
}: OrderCheckoutWorkspaceProps) {
  const [repricing, setRepricing] = useState<RepricingSummary | null>(null);
  const [hasUnsavedLineEdits, setHasUnsavedLineEdits] = useState(false);
  const [lineShortages, setLineShortages] =
    useState<ReadonlyMap<number, string>>(EMPTY_LINE_SHORTAGES);
  const [outOfStockBanner, setOutOfStockBanner] = useState<string | null>(null);
  const [isCheckoutOpen, setIsCheckoutOpen] = useState(
    () =>
      autoOpenCheckout &&
      order.order_status === 'DRAFT' &&
      canWrite &&
      isBranchActive &&
      order.estimated_grand_total > 0
  );
  const [isCancelOpen, setIsCancelOpen] = useState(false);

  const isDraftEditable = order.order_status === 'DRAFT' && canWrite;

  const openCheckout = useCallback(() => setIsCheckoutOpen(true), []);
  const clearShortages = useCallback(() => {
    setLineShortages((prev) => (prev.size === 0 ? prev : EMPTY_LINE_SHORTAGES));
    setOutOfStockBanner(null);
  }, []);

  return (
    <>
      {order.order_status === 'DRAFT' && !isBranchActive ? (
        <Alert variant="warning" title="Branch is inactive">
          This branch is inactive. Draft orders cannot be edited or checked out
          until the branch is reactivated.
        </Alert>
      ) : order.order_status === 'DRAFT' && !canWrite ? (
        <Alert variant="info" title="Draft is read-only">
          {runtime === 'Cloud'
            ? 'Draft orders can only be edited or cancelled on a BranchLocal POS terminal.'
            : 'Your account lacks sales:write permission to modify or cancel this draft.'}
        </Alert>
      ) : null}

      {order.order_status === 'DRAFT' && repricing ? (
        <OrderRepricingAlert repricing={repricing} />
      ) : null}

      <OrderCheckoutSection
        order={order}
        canWrite={canWrite}
        isDraftEditable={isDraftEditable}
        hasUnsavedLineEdits={hasUnsavedLineEdits}
        isCheckoutModalOpen={isCheckoutOpen}
        isCancelModalOpen={isCancelOpen}
        repricing={repricing}
        outOfStockBanner={outOfStockBanner}
        lineShortages={lineShortages}
        buildInvoiceDetailPath={buildInvoiceDetailPath}
        onOpenCheckoutModal={openCheckout}
        onCloseCheckoutModal={() => setIsCheckoutOpen(false)}
        onOutOfStock={(shortages, banner) => {
          setLineShortages(shortages);
          setOutOfStockBanner(banner);
        }}
        onRefetchOrder={onRefetchOrder}
      />

      <div className="grid grid-cols-1 items-start gap-6 xl:grid-cols-[minmax(0,1fr)_340px] print:block">
        <div className="flex min-w-0 flex-col gap-6">
          {isDraftEditable ? (
            <OrderLinesEditor
              key={order.sales_order_id}
              order={order}
              externalLineErrors={lineShortages}
              scannerEnabled={!isCheckoutOpen && !isCancelOpen}
              onClearExternalLineErrors={clearShortages}
              onDirtyChange={setHasUnsavedLineEdits}
              onRepricingDetected={setRepricing}
            />
          ) : (
            <OrderLinesReadOnlyTable
              lines={order.lines}
              currencyCode={order.currency_code}
            />
          )}
        </div>

        <aside className="xl:sticky xl:top-[84px] print:static print:mt-4">
          <OrderDetailSummaryCard
            order={order}
            branchLabel={branchLabel}
            canWrite={canWrite}
            hasUnsavedLineEdits={hasUnsavedLineEdits}
            onOpenCancelModal={() => setIsCancelOpen(true)}
            onOpenCheckoutModal={openCheckout}
          />
        </aside>
      </div>

      {isDraftEditable && isCancelOpen ? (
        <CancelOrderModal
          orderId={order.sales_order_id}
          orderNo={order.order_no}
          branchId={order.branch_id}
          onClose={() => setIsCancelOpen(false)}
        />
      ) : null}
    </>
  );
}
