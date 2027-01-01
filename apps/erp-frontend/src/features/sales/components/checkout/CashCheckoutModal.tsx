import { Banknote } from 'lucide-react';
import { Modal } from '../../../../components/ui/Modal';
import type { SalesOrder } from '../../../../types/api';
import { useCashCheckoutForm } from '../../hooks/useCashCheckoutForm';
import type { RepricingSummary } from '../../schemas/salesOrderSchema';
import { CheckoutFormBody } from './CheckoutFormBody';
import { CheckoutModalFooter } from './CheckoutModalFooter';
import { CheckoutReceiptView } from './CheckoutReceiptView';

const FORM_ID = 'cash-checkout-form';

export interface CashCheckoutModalProps {
  order: SalesOrder;
  repricing: RepricingSummary | null;
  buildInvoiceDetailPath: (id: string) => string;
  onClose: () => void;
  onOutOfStock: (
    lineErrors: ReadonlyMap<number, string>,
    bannerMessage: string | null
  ) => void;
  onRefetchOrder: () => void;
}

export function CashCheckoutModal({
  order,
  repricing,
  buildInvoiceDetailPath,
  onClose,
  onOutOfStock,
  onRefetchOrder,
}: CashCheckoutModalProps) {
  const {
    form,
    isBusy,
    receipt,
    pendingAttempt,
    errorBanner,
    submit,
    restorePending,
  } = useCashCheckoutForm({
    order,
    onClose,
    onOutOfStock,
    onRefetchOrder,
  });

  return (
    <Modal
      open
      closeDisabled={isBusy}
      onClose={onClose}
      eyebrow={receipt ? 'Receipt Confirmed' : order.order_no}
      title="Cash Checkout"
      icon={<Banknote className="text-primary h-5 w-5" aria-hidden="true" />}
      footer={
        <CheckoutModalFooter
          formId={FORM_ID}
          invoiceDetailPath={
            receipt ? buildInvoiceDetailPath(receipt.invoice_id) : null
          }
          isBusy={isBusy}
          onClose={onClose}
        />
      }
    >
      {receipt ? (
        <CheckoutReceiptView result={receipt} order={order} />
      ) : (
        <CheckoutFormBody
          formId={FORM_ID}
          order={order}
          repricing={repricing}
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
