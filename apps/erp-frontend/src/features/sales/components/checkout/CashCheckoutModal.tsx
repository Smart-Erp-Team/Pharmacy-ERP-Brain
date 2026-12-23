import { useMemo, useRef, useState } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { Banknote } from 'lucide-react';
import { useForm } from 'react-hook-form';
import { toast } from '../../../../lib/toast';
import { Modal } from '../../../../components/ui/Modal';
import { posSessionStorage } from '../../../../lib/api/posSessionStorage';
import type {
  NormalizedCompleteSalesOrderResult,
  SalesOrder,
} from '../../../../types/api';
import { useCompleteSalesOrderMutation } from '../../hooks/useSalesOrders';
import { mapCheckoutApiError } from '../../schemas/checkoutErrorMapper';
import {
  CHECKOUT_NOTE_OTHER,
  buildCheckoutAttemptScope,
  buildDefaultCheckoutFormValues,
  clearExplicitAttemptIfDefinitiveError,
  createCashCheckoutSchema,
  resolvePendingCheckout,
  toCompleteSalesOrderPayload,
  type CashCheckoutFormValues,
} from '../../schemas/checkoutSchema';
import type { RepricingSummary } from '../../schemas/salesOrderSchema';
import { CheckoutFormBody, type CheckoutBanner } from './CheckoutFormBody';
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
  const scope = buildCheckoutAttemptScope(order);
  const [pendingAttempt, setPendingAttempt] = useState(() =>
    posSessionStorage.getPendingAttempt(scope)
  );
  const [receipt, setReceipt] =
    useState<NormalizedCompleteSalesOrderResult | null>(null);
  const [errorBanner, setErrorBanner] = useState<CheckoutBanner | null>(null);
  const total = order.estimated_grand_total;
  const schema = useMemo(() => createCashCheckoutSchema(total), [total]);
  const form = useForm<CashCheckoutFormValues>({
    resolver: zodResolver(schema),
    defaultValues: buildDefaultCheckoutFormValues(pendingAttempt, total),
    mode: 'onTouched',
  });
  const submitting = useRef(false);
  const completeMutation = useCompleteSalesOrderMutation();
  const isBusy = form.formState.isSubmitting || completeMutation.isPending;
  const submit = async (values: CashCheckoutFormValues) => {
    if (submitting.current) return;
    setErrorBanner(null);
    const payload = toCompleteSalesOrderPayload(values);
    const pending = posSessionStorage.getPendingAttempt(scope);
    const { conflict, explicitKey } = resolvePendingCheckout(payload, pending);
    if (conflict) {
      setPendingAttempt(pending);
      return setErrorBanner(conflict);
    }
    submitting.current = true;
    try {
      const completed = await completeMutation.mutateAsync({
        orderId: order.sales_order_id,
        branchId: order.branch_id,
        payload,
        idempotencyKey: explicitKey,
      });
      if (explicitKey) posSessionStorage.clearPendingAttempt(scope);
      setReceipt(completed);
      toast.success(`Invoice ${completed.invoice_no} issued.`);
    } catch (error: unknown) {
      submitting.current = false;
      clearExplicitAttemptIfDefinitiveError(scope, explicitKey, error);
      setPendingAttempt(posSessionStorage.getPendingAttempt(scope));
      const mapped = mapCheckoutApiError(error, form.setError, undefined, {
        orderLines: order.lines,
        useCustomNoteField:
          form.getValues('note_choice') === CHECKOUT_NOTE_OTHER,
      });
      if (mapped.shouldRefetchOrder) onRefetchOrder();
      if (mapped.isOutOfStock) {
        onOutOfStock(mapped.lineErrors, mapped.bannerMessage);
        onClose();
        return;
      }
      if (mapped.bannerMessage || mapped.lineErrors.size > 0) {
        const lineIssues = Array.from(mapped.lineErrors.entries()).map(
          ([index, issue]) => {
            const line = order.lines[index];
            const label =
              line?.product_name?.trim() ||
              line?.product_sku?.trim() ||
              `Line ${index + 1}`;
            return `${label}: ${issue}`;
          }
        );
        const combined =
          lineIssues.length > 0
            ? [mapped.bannerMessage, ...lineIssues].filter(Boolean).join(' ')
            : (mapped.bannerMessage ?? 'Unable to complete cash checkout.');
        setErrorBanner({
          title: mapped.bannerTitle,
          supportRef: mapped.supportRef,
          message: combined,
        });
      }
    }
  };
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
          onRestore={() => {
            const original = buildDefaultCheckoutFormValues(
              pendingAttempt,
              total
            );
            const options = { shouldValidate: true, shouldDirty: true };
            form.setValue('paid_amount', original.paid_amount, options);
            form.setValue('note_choice', original.note_choice, options);
            form.setValue('note', original.note, options);
            setErrorBanner(null);
          }}
          form={form}
          isBusy={isBusy}
          onSubmit={(e) => void form.handleSubmit(submit)(e)}
        />
      )}
    </Modal>
  );
}
