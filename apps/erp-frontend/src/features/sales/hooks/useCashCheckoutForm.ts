import { useMemo, useRef, useState } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { useForm } from 'react-hook-form';
import { posSessionStorage } from '../../../lib/api/posSessionStorage';
import { toast } from '../../../lib/toast';
import type {
  NormalizedCompleteSalesOrderResult,
  SalesOrder,
} from '../../../types/api';
import { mapCheckoutApiError } from '../schemas/checkoutErrorMapper';
import {
  CHECKOUT_NOTE_OTHER,
  buildCheckoutAttemptScope,
  buildDefaultCheckoutFormValues,
  clearExplicitAttemptIfDefinitiveError,
  createCashCheckoutSchema,
  resolvePendingCheckout,
  toCompleteSalesOrderPayload,
  type CashCheckoutFormValues,
} from '../schemas/checkoutSchema';
import type { CheckoutBanner } from '../components/checkout/CheckoutFormBody';
import { useCompleteSalesOrderMutation } from './useSalesOrders';

export interface UseCashCheckoutFormParams {
  order: SalesOrder;
  onClose: () => void;
  onOutOfStock: (
    lineErrors: ReadonlyMap<number, string>,
    bannerMessage: string | null
  ) => void;
  onRefetchOrder: () => void;
}

export function useCashCheckoutForm({
  order,
  onClose,
  onOutOfStock,
  onRefetchOrder,
}: UseCashCheckoutFormParams) {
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
      setErrorBanner(conflict);
      return;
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

  const restorePending = () => {
    const original = buildDefaultCheckoutFormValues(pendingAttempt, total);
    const options = { shouldValidate: true, shouldDirty: true };
    form.setValue('paid_amount', original.paid_amount, options);
    form.setValue('note_choice', original.note_choice, options);
    form.setValue('note', original.note, options);
    setErrorBanner(null);
  };

  return {
    form,
    isBusy,
    receipt,
    pendingAttempt,
    errorBanner,
    submit,
    restorePending,
  };
}
