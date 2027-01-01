import { useRef, useState, type BaseSyntheticEvent } from 'react';
import type { UseFormReset, UseFormSetError } from 'react-hook-form';
import { useNavigate } from 'react-router-dom';
import { type ErrorFeedback } from '../../../lib/api/errorFormatting';
import { toast } from '../../../lib/toast';
import { flushCartPersistence, useCartStore } from '../../../stores/cartStore';
import { useCreateSalesOrderMutation } from './useSalesOrders';
import {
  applySalesOrderLinesApiError,
  formatSalesOrderMutationErrorFeedback,
} from '../schemas/salesOrderErrorMapper';
import {
  parsePositiveNumber,
  toCreateSalesOrderPayload,
  type SalesOrderLinesFormValues,
} from '../schemas/salesOrderSchema';

export interface UsePosCartSubmitOptions {
  userId: string;
  branchId: string;
  setError: UseFormSetError<SalesOrderLinesFormValues>;
  reset: UseFormReset<SalesOrderLinesFormValues>;
  buildOrderDetailPath: (id: string) => string;
}

/**
 * Handles POS draft creation with a synchronous ref mutex (`submittingRef`)
 * so rapid double-clicks before React flushes `isSubmitting` never fire two
 * `POST /sales-orders` requests (`CONC-001`).
 */
export function usePosCartSubmit({
  userId,
  branchId,
  setError,
  reset,
  buildOrderDetailPath,
}: UsePosCartSubmitOptions) {
  const navigate = useNavigate();
  const createMutation = useCreateSalesOrderMutation();
  const submittingRef = useRef(false);
  const [submitError, setSubmitError] = useState<ErrorFeedback | null>(null);
  const [submitIntent, setSubmitIntent] = useState<'draft' | 'checkout'>(
    'draft'
  );

  const onSubmit = async (
    values: SalesOrderLinesFormValues,
    event?: BaseSyntheticEvent
  ) => {
    if (submittingRef.current) {
      return;
    }
    submittingRef.current = true;
    setSubmitError(null);
    flushCartPersistence();

    const submittedSnapshot = values.lines.map((line) => ({
      productId: line.product_id.trim(),
      productUomId: line.product_uom_id.trim(),
      productName: line.product_name ?? line.product_id,
      uomName: line.uom_code ?? '',
      sku: line.product_sku ?? '',
      quantity: parsePositiveNumber(line.entered_qty) ?? 0,
      unitPrice: line.unit_price_preview ?? null,
      ...(typeof line.tax_rate_preview === 'number'
        ? { taxRate: line.tax_rate_preview }
        : {}),
    }));
    const shouldOpenCheckout =
      event?.nativeEvent instanceof SubmitEvent &&
      event.nativeEvent.submitter instanceof HTMLButtonElement &&
      event.nativeEvent.submitter.dataset.submitIntent === 'checkout';
    setSubmitIntent(shouldOpenCheckout ? 'checkout' : 'draft');

    try {
      const created = await createMutation.mutateAsync({
        payload: toCreateSalesOrderPayload(branchId, values),
      });
      toast.success(`Draft order ${created.order_no} saved.`);
      if (
        !useCartStore
          .getState()
          .clearSubmittedCart(userId, branchId, submittedSnapshot)
      ) {
        return;
      }
      reset({ lines: [] });
      const detailPath = buildOrderDetailPath(created.sales_order_id);
      navigate(
        shouldOpenCheckout && created.estimated_grand_total > 0
          ? `${detailPath}?checkout=1`
          : detailPath
      );
    } catch (error: unknown) {
      setSubmitError(
        formatSalesOrderMutationErrorFeedback(
          error,
          applySalesOrderLinesApiError(
            error,
            setError,
            'Unable to save draft sales order. Please try again.'
          ),
          'Could not save draft'
        )
      );
    } finally {
      submittingRef.current = false;
    }
  };

  return {
    createMutation,
    submitError,
    setSubmitError,
    submitIntent,
    setSubmitIntent,
    onSubmit,
  };
}
