import { useEffect } from 'react';
import { posSessionStorage } from '../../../../lib/api/posSessionStorage';
import type { SalesOrder } from '../../../../types/api';
import {
  CHECKOUT_OPERATION,
  EMPTY_LINE_SHORTAGES,
  isEditableKeyboardTarget,
} from '../../schemas/checkoutSchema';
import type { RepricingSummary } from '../../schemas/salesOrderSchema';
import { CashCheckoutModal } from './CashCheckoutModal';
import { CheckoutPendingAttemptBanner } from './CheckoutPendingAttemptBanner';
import { OrderOutOfStockAlert } from './OrderOutOfStockAlert';

export interface OrderCheckoutSectionProps {
  order: SalesOrder;
  canWrite: boolean;
  isDraftEditable: boolean;
  hasUnsavedLineEdits: boolean;
  isCheckoutModalOpen: boolean;
  isCancelModalOpen: boolean;
  repricing: RepricingSummary | null;
  outOfStockBanner: string | null;
  lineShortages?: ReadonlyMap<number, string>;
  buildInvoiceDetailPath: (id: string) => string;
  onOpenCheckoutModal: () => void;
  onCloseCheckoutModal: () => void;
  onOutOfStock: (
    lineErrors: ReadonlyMap<number, string>,
    bannerMessage: string | null
  ) => void;
  onRefetchOrder: () => void;
}

export function OrderCheckoutSection({
  order,
  canWrite,
  isDraftEditable,
  hasUnsavedLineEdits,
  isCheckoutModalOpen,
  isCancelModalOpen,
  repricing,
  outOfStockBanner,
  lineShortages = EMPTY_LINE_SHORTAGES,
  buildInvoiceDetailPath,
  onOpenCheckoutModal,
  onCloseCheckoutModal,
  onOutOfStock,
  onRefetchOrder,
}: OrderCheckoutSectionProps) {
  const isDraftOrder = order.order_status === 'DRAFT';
  const hasPositiveTotal = order.estimated_grand_total > 0;
  const canTriggerShortcut =
    isDraftEditable &&
    isDraftOrder &&
    hasPositiveTotal &&
    !hasUnsavedLineEdits &&
    !isCheckoutModalOpen &&
    !isCancelModalOpen;

  useEffect(() => {
    if (!canTriggerShortcut) {
      return undefined;
    }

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
      onOpenCheckoutModal();
    };

    window.addEventListener('keydown', handleKeyDown);
    return () => {
      window.removeEventListener('keydown', handleKeyDown);
    };
  }, [canTriggerShortcut, onOpenCheckoutModal]);

  // Allow recovering an unconfirmed checkout reply on COMPLETED orders too
  // (replaying the same Idempotency-Key returns the confirmed receipt safely).
  const pagePendingAttempt =
    order.order_status !== 'CANCELLED' && !isCheckoutModalOpen && canWrite
      ? posSessionStorage.getPendingAttempt({
          branchId: order.branch_id,
          operation: CHECKOUT_OPERATION,
          entityId: order.sales_order_id,
        })
      : null;

  return (
    <>
      {isDraftOrder && !isCheckoutModalOpen && outOfStockBanner ? (
        <OrderOutOfStockAlert
          bannerMessage={outOfStockBanner}
          lineShortages={lineShortages}
          orderLines={order.lines}
        />
      ) : null}

      {pagePendingAttempt ? (
        <CheckoutPendingAttemptBanner
          attempt={pagePendingAttempt}
          currencyCode={order.currency_code}
          actionLabel="Resume Cash Checkout"
          onAction={onOpenCheckoutModal}
        />
      ) : null}

      {isCheckoutModalOpen ? (
        <CashCheckoutModal
          order={order}
          repricing={repricing}
          buildInvoiceDetailPath={buildInvoiceDetailPath}
          onClose={onCloseCheckoutModal}
          onOutOfStock={onOutOfStock}
          onRefetchOrder={onRefetchOrder}
        />
      ) : null}
    </>
  );
}
