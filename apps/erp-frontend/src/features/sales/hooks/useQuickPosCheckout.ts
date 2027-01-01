import { useMemo, useRef, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { zodResolver } from '@hookform/resolvers/zod';
import { useForm } from 'react-hook-form';
import { posSessionStorage } from '../../../lib/api/posSessionStorage';
import { toast } from '../../../lib/toast';
import type { CartItem, CartPreviewTotals } from '../../../stores/cartStore';
import type {
  NormalizedCompleteSalesOrderResult,
  NormalizedSalesOrder,
  SalesOrder,
} from '../../../types/api';
import type { CheckoutBanner } from '../components/checkout/CheckoutFormBody';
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
import { formatCurrencyAmount } from '../schemas/salesOrderSchema';
import {
  buildPreviewSalesOrder,
  hasGrandTotalMismatch,
} from './quickPosHelpers';
import { salesKeys } from './salesKeys';
import { useCompleteSalesOrderMutation } from './useSalesOrders';

export interface UseQuickPosCheckoutParams {
  branchId: string;
  currencyCode: string;
  items: readonly CartItem[];
  previewTotals: CartPreviewTotals;
  activeDraftOrder: NormalizedSalesOrder | null;
  createOrSyncDraft: () => Promise<NormalizedSalesOrder | null>;
  onCheckoutSuccess: (submittedItems: readonly CartItem[]) => void;
  onOutOfStock: (
    lineErrors: ReadonlyMap<number, string>,
    bannerMessage: string | null
  ) => void;
  onClose: () => void;
}

export function useQuickPosCheckout(params: UseQuickPosCheckoutParams) {
  const { activeDraftOrder, branchId, currencyCode, items, previewTotals } =
    params;
  const [receipt, setReceipt] = useState<{
    result: NormalizedCompleteSalesOrderResult;
    order: SalesOrder;
  } | null>(null);
  const [errorBanner, setErrorBanner] = useState<CheckoutBanner | null>(null);
  const [draftOverride, setDraftOverride] =
    useState<NormalizedSalesOrder | null>(activeDraftOrder);
  const [isSyncingDraft, setIsSyncingDraft] = useState(false);

  const effectiveDraft = draftOverride ?? activeDraftOrder;
  const displayOrder: SalesOrder = useMemo(
    () =>
      effectiveDraft ??
      buildPreviewSalesOrder(branchId, currencyCode, items, previewTotals),
    [branchId, currencyCode, effectiveDraft, items, previewTotals]
  );
  const scope = effectiveDraft
    ? buildCheckoutAttemptScope(effectiveDraft)
    : null;
  const [pendingAttempt, setPendingAttempt] = useState(() =>
    scope ? posSessionStorage.getPendingAttempt(scope) : null
  );
  const total = displayOrder.estimated_grand_total;
  const schema = useMemo(() => createCashCheckoutSchema(total), [total]);
  const form = useForm<CashCheckoutFormValues>({
    resolver: zodResolver(schema),
    defaultValues: buildDefaultCheckoutFormValues(pendingAttempt, total),
    mode: 'onTouched',
  });
  const queryClient = useQueryClient();
  const submitting = useRef(false);
  const completeMutation = useCompleteSalesOrderMutation();
  const isBusy =
    isSyncingDraft || form.formState.isSubmitting || completeMutation.isPending;

  const submit = async (values: CashCheckoutFormValues) => {
    if (submitting.current) return;
    submitting.current = true;
    setErrorBanner(null);
    const snapshot = [...items];
    const payload = toCompleteSalesOrderPayload(values);
    let syncedOrder: NormalizedSalesOrder | null =
      draftOverride ?? activeDraftOrder;
    let usedExplicitKey: string | undefined;
    try {
      setIsSyncingDraft(true);
      const synced = await params.createOrSyncDraft();
      setIsSyncingDraft(false);
      if (!synced) {
        submitting.current = false;
        return;
      }
      syncedOrder = synced;
      setDraftOverride(synced);
      const nextScope = buildCheckoutAttemptScope(synced);
      const pending = posSessionStorage.getPendingAttempt(nextScope);
      if (
        !pending &&
        hasGrandTotalMismatch(
          synced,
          effectiveDraft
            ? effectiveDraft.estimated_grand_total
            : previewTotals.grandTotal,
          payload.cash_tendered_amount
        )
      ) {
        const formatted = formatCurrencyAmount(
          synced.estimated_grand_total,
          synced.currency_code
        );
        form.setValue('paid_amount', synced.estimated_grand_total.toFixed(2), {
          shouldValidate: true,
          shouldDirty: true,
        });
        setErrorBanner({
          title: 'Prices updated',
          message: `Prices updated to ${formatted}. Please review and click Complete Cash Checkout.`,
        });
        submitting.current = false;
        return;
      }
      const { conflict, explicitKey } = resolvePendingCheckout(
        payload,
        pending
      );
      if (conflict) {
        setPendingAttempt(pending);
        setErrorBanner(conflict);
        submitting.current = false;
        return;
      }
      usedExplicitKey = explicitKey;
      const completed = await completeMutation.mutateAsync({
        orderId: synced.sales_order_id,
        branchId: synced.branch_id,
        payload,
        idempotencyKey: explicitKey,
      });
      if (explicitKey) posSessionStorage.clearPendingAttempt(nextScope);
      setReceipt({ result: completed, order: synced });
      params.onCheckoutSuccess(snapshot);
      toast.success(`Invoice ${completed.invoice_no} issued.`);
    } catch (error: unknown) {
      setIsSyncingDraft(false);
      submitting.current = false;
      const targetOrder = syncedOrder;
      if (targetOrder) {
        const errScope = buildCheckoutAttemptScope(targetOrder);
        clearExplicitAttemptIfDefinitiveError(errScope, usedExplicitKey, error);
        setPendingAttempt(posSessionStorage.getPendingAttempt(errScope));
      }
      const targetLines = targetOrder?.lines ?? displayOrder.lines;
      const mapped = mapCheckoutApiError(error, form.setError, undefined, {
        orderLines: targetLines,
        useCustomNoteField:
          form.getValues('note_choice') === CHECKOUT_NOTE_OTHER,
      });
      if (mapped.shouldRefetchOrder && targetOrder) {
        void Promise.all([
          queryClient.invalidateQueries({
            queryKey: salesKeys.orders.detail(targetOrder.sales_order_id),
          }),
          queryClient.invalidateQueries({
            queryKey: salesKeys.orders.lists(),
          }),
        ]);
      }
      if (mapped.isOutOfStock) {
        params.onOutOfStock(mapped.lineErrors, mapped.bannerMessage);
        params.onClose();
        return;
      }
      if (mapped.bannerMessage || mapped.lineErrors.size > 0) {
        const lineIssues = Array.from(mapped.lineErrors.entries()).map(
          ([index, issue]) => {
            const line = targetLines[index];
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
    const orig = buildDefaultCheckoutFormValues(pendingAttempt, total);
    const opts = { shouldValidate: true, shouldDirty: true };
    form.setValue('paid_amount', orig.paid_amount, opts);
    form.setValue('note_choice', orig.note_choice, opts);
    form.setValue('note', orig.note, opts);
    setErrorBanner(null);
  };

  return {
    receipt,
    errorBanner,
    displayOrder,
    pendingAttempt,
    form,
    isBusy,
    submit,
    restorePending,
  };
}
