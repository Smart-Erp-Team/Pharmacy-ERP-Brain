import { useMemo, useState } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { Banknote } from 'lucide-react';
import { useForm } from 'react-hook-form';
import { toast } from 'react-toastify';
import { Modal } from '../../../../components/ui/Modal';
import { posSessionStorage } from '../../../../lib/api/posSessionStorage';
import { useCartStore } from '../../../../stores/cartStore';
import type {
  NormalizedCompleteSalesOrderResult,
  SalesOrder,
} from '../../../../types/api';
import { useCompleteSalesOrderMutation } from '../../hooks/useSalesOrders';
import { mapCheckoutApiError } from '../../schemas/checkoutErrorMapper';
import {
  buildCheckoutAttemptScope,
  buildDefaultCheckoutFormValues,
  clearExplicitAttemptIfDefinitiveError,
  createCashCheckoutSchema,
  resolveExplicitPendingCheckoutKey,
  toCompleteSalesOrderPayload,
  type CashCheckoutFormValues,
} from '../../schemas/checkoutSchema';
import type { RepricingSummary } from '../../schemas/salesOrderSchema';
import { CheckoutFormBody } from './CheckoutFormBody';
import { CheckoutModalFooter } from './CheckoutModalFooter';
import { CheckoutReceiptView } from './CheckoutReceiptView';

const FORM_ID = 'cash-checkout-form';

export interface CashCheckoutModalProps {
  open: boolean;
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
  open,
  order,
  repricing,
  buildInvoiceDetailPath,
  onClose,
  onOutOfStock,
  onRefetchOrder,
}: CashCheckoutModalProps) {
  const scope = buildCheckoutAttemptScope(order);
  const [pendingAttempt, setPendingAttempt] = useState(() =>
    posSessionStorage.getPendingAttempt(scope)
  );
  const [receipt, setReceipt] =
    useState<NormalizedCompleteSalesOrderResult | null>(null);
  const [errorBanner, setErrorBanner] = useState<{
    title: string;
    message: string;
  } | null>(null);

  const schema = useMemo(
    () => createCashCheckoutSchema(order.estimated_grand_total),
    [order.estimated_grand_total]
  );
  const form = useForm<CashCheckoutFormValues>({
    resolver: zodResolver(schema),
    defaultValues: buildDefaultCheckoutFormValues(pendingAttempt),
    mode: 'onTouched',
  });
  const completeMutation = useCompleteSalesOrderMutation();
  const isBusy = form.formState.isSubmitting || completeMutation.isPending;

  const onSubmit = form.handleSubmit(async (values) => {
    setErrorBanner(null);
    const payload = toCompleteSalesOrderPayload(values);
    const explicitKey = resolveExplicitPendingCheckoutKey(scope, payload);
    try {
      const completed = await completeMutation.mutateAsync({
        orderId: order.sales_order_id,
        branchId: order.branch_id,
        payload,
        idempotencyKey: explicitKey,
      });
      if (explicitKey) posSessionStorage.clearPendingAttempt(scope);
      useCartStore.getState().clearCart();
      setPendingAttempt(null);
      setReceipt(completed);
      toast.success(`Invoice ${completed.invoice_no} issued.`);
    } catch (error: unknown) {
      clearExplicitAttemptIfDefinitiveError(scope, explicitKey, error);
      setPendingAttempt(posSessionStorage.getPendingAttempt(scope));
      const mapped = mapCheckoutApiError(error, form.setError);
      if (mapped.shouldRefetchOrder) onRefetchOrder();
      if (mapped.isOutOfStock) {
        onOutOfStock(mapped.lineErrors, mapped.bannerMessage);
        onClose();
        return;
      }
      if (mapped.bannerMessage) {
        setErrorBanner({
          title: mapped.bannerTitle,
          message: mapped.bannerMessage,
        });
      }
    }
  });

  return (
    <Modal
      open={open}
      onClose={() => {
        if (!isBusy) onClose();
      }}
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
        <CheckoutReceiptView result={receipt} />
      ) : (
        <CheckoutFormBody
          formId={FORM_ID}
          order={order}
          repricing={repricing}
          pendingAttempt={pendingAttempt}
          errorBanner={errorBanner}
          form={form}
          isBusy={isBusy}
          onSubmit={onSubmit}
        />
      )}
    </Modal>
  );
}
