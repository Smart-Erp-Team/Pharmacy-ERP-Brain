import { useRef, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { zodResolver } from '@hookform/resolvers/zod';
import { useForm, useWatch } from 'react-hook-form';
import { ApiClientError } from '../../../lib/api/client';
import { type ErrorFeedback } from '../../../lib/api/errorFormatting';
import { toast } from '../../../lib/toast';
import {
  applyCancelOrderApiError,
  formatSalesOrderMutationErrorFeedback,
} from '../schemas/salesOrderErrorMapper';
import {
  CANCEL_ORDER_REASON_OTHER,
  cancelSalesOrderFormSchema,
  toCancelSalesOrderPayload,
  type CancelSalesOrderFormValues,
} from '../schemas/salesOrderSchema';
import { salesKeys } from './salesKeys';
import { useCancelSalesOrderMutation } from './useSalesOrders';

export function useCancelOrderForm(
  orderId: string,
  orderNo: string,
  branchId: string,
  onClose: () => void
) {
  const queryClient = useQueryClient();
  const [submitError, setSubmitError] = useState<ErrorFeedback | null>(null);
  const submitting = useRef(false);
  const cancelMutation = useCancelSalesOrderMutation();
  const form = useForm<CancelSalesOrderFormValues>({
    resolver: zodResolver(cancelSalesOrderFormSchema),
    defaultValues: { reason_choice: '', custom_reason: '' },
    mode: 'onTouched',
  });
  const [choice, customReason] = useWatch({
    control: form.control,
    name: ['reason_choice', 'custom_reason'],
  });
  const custom = choice === CANCEL_ORDER_REASON_OTHER;
  const busy = form.formState.isSubmitting || cancelMutation.isPending;

  const onSubmit = async (values: CancelSalesOrderFormValues) => {
    if (submitting.current) return;
    submitting.current = true;
    setSubmitError(null);
    try {
      await cancelMutation.mutateAsync({
        orderId,
        branchId,
        payload: toCancelSalesOrderPayload(values),
      });
      toast.success(`Draft order ${orderNo} cancelled.`);
      onClose();
    } catch (error: unknown) {
      submitting.current = false;
      if (
        error instanceof ApiClientError &&
        error.code === 'INVALID_STATE_TRANSITION'
      ) {
        void Promise.all([
          queryClient.invalidateQueries({
            queryKey: salesKeys.orders.detail(orderId),
          }),
          queryClient.invalidateQueries({
            queryKey: salesKeys.orders.lists(),
          }),
        ]);
      }
      setSubmitError(
        formatSalesOrderMutationErrorFeedback(
          error,
          applyCancelOrderApiError(error, form.setError, custom),
          'Cancellation failed'
        )
      );
    }
  };

  return {
    form,
    submitError,
    setSubmitError,
    custom,
    customReason,
    busy,
    onSubmit,
  };
}
