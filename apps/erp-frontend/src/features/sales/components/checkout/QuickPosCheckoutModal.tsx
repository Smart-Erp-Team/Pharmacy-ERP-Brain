import { Banknote } from 'lucide-react';
import { Modal } from '../../../../components/ui/Modal';
import type { CartItem, CartPreviewTotals } from '../../../../stores/cartStore';
import type { NormalizedSalesOrder } from '../../../../types/api';
import { useQuickPosCheckout } from '../../hooks/useQuickPosCheckout';
import { CheckoutFormBody } from './CheckoutFormBody';
import { CheckoutModalFooter } from './CheckoutModalFooter';
import { CheckoutReceiptView } from './CheckoutReceiptView';

const FORM_ID = 'quick-pos-checkout-form';

export interface QuickPosCheckoutModalProps {
  branchId: string;
  currencyCode: string;
  items: readonly CartItem[];
  previewTotals: CartPreviewTotals;
  activeDraftOrder: NormalizedSalesOrder | null;
  buildInvoiceDetailPath: (id: string) => string;
  createOrSyncDraft: () => Promise<NormalizedSalesOrder | null>;
  onCheckoutSuccess: (submittedItems: readonly CartItem[]) => void;
  onOutOfStock: (
    lineErrors: ReadonlyMap<number, string>,
    bannerMessage: string | null
  ) => void;
  onClose: () => void;
  onNewSale: () => void;
}

export function QuickPosCheckoutModal(props: QuickPosCheckoutModalProps) {
  const {
    receipt,
    errorBanner,
    displayOrder,
    pendingAttempt,
    form,
    isBusy,
    submit,
    restorePending,
  } = useQuickPosCheckout(props);

  return (
    <Modal
      open
      closeDisabled={isBusy}
      onClose={receipt ? props.onNewSale : props.onClose}
      eyebrow={receipt ? 'Receipt Confirmed' : displayOrder.order_no}
      title="Cash Checkout"
      icon={<Banknote className="text-primary h-5 w-5" aria-hidden="true" />}
      footer={
        <CheckoutModalFooter
          formId={FORM_ID}
          invoiceDetailPath={
            receipt
              ? props.buildInvoiceDetailPath(receipt.result.invoice_id)
              : null
          }
          isBusy={isBusy}
          onClose={receipt ? props.onNewSale : props.onClose}
          onNewSale={receipt ? props.onNewSale : undefined}
        />
      }
    >
      {receipt ? (
        <CheckoutReceiptView
          result={receipt.result}
          order={receipt.order}
          onNewSale={props.onNewSale}
        />
      ) : (
        <CheckoutFormBody
          formId={FORM_ID}
          order={displayOrder}
          repricing={null}
          pendingAttempt={pendingAttempt}
          errorBanner={errorBanner}
          onRestore={restorePending}
          form={form}
          isBusy={isBusy}
          onSubmit={(e) => void form.handleSubmit(submit)(e)}
        />
      )}
    </Modal>
  );
}
