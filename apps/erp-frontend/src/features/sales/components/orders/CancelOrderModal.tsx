import { type ErrorFeedback } from '../../../../lib/api/errorFormatting';
import { useRef, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { zodResolver } from '@hookform/resolvers/zod';
import { Ban } from 'lucide-react';
import { useForm, useWatch } from 'react-hook-form';
import { ApiClientError } from '../../../../lib/api/client';
import { toast } from '../../../../lib/toast';
import { ErrorAlert } from '../../../../components/ui/ErrorAlert';
import { Button } from '../../../../components/ui/Button';
import { Modal } from '../../../../components/ui/Modal';
import { Select } from '../../../../components/ui/Select';
import { Textarea } from '../../../../components/ui/Textarea';
import { salesKeys } from '../../hooks/salesKeys';
import { useCancelSalesOrderMutation } from '../../hooks/useSalesOrders';
import {
  applyCancelOrderApiError,
  formatSalesOrderMutationErrorFeedback,
} from '../../schemas/salesOrderErrorMapper';
import {
  CANCEL_ORDER_REASON_OPTIONS,
  CANCEL_ORDER_REASON_OTHER,
  CANCEL_REASON_MAX_LENGTH,
  cancelSalesOrderFormSchema,
  toCancelSalesOrderPayload,
  type CancelSalesOrderFormValues,
} from '../../schemas/salesOrderSchema';

export interface CancelOrderModalProps {
  orderId: string;
  orderNo: string;
  branchId: string;
  onClose: () => void;
}

export function CancelOrderModal({
  orderId,
  orderNo,
  branchId,
  onClose,
}: CancelOrderModalProps) {
  const queryClient = useQueryClient();
  const [submitError, setSubmitError] = useState<ErrorFeedback | null>(null);
  const submitting = useRef(false);
  const cancelMutation = useCancelSalesOrderMutation();
  const {
    register,
    handleSubmit,
    setError,
    control,
    formState: { errors, isSubmitting },
  } = useForm<CancelSalesOrderFormValues>({
    resolver: zodResolver(cancelSalesOrderFormSchema),
    defaultValues: { reason_choice: '', custom_reason: '' },
    mode: 'onTouched',
  });

  const [choice, customReason] = useWatch({
    control,
    name: ['reason_choice', 'custom_reason'],
  });
  const custom = choice === CANCEL_ORDER_REASON_OTHER;
  const busy = isSubmitting || cancelMutation.isPending;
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
          applyCancelOrderApiError(error, setError, custom),
          'Cancellation failed'
        )
      );
    }
  };

  return (
    <Modal
      size="sm"
      open
      closeDisabled={busy}
      onClose={onClose}
      eyebrow="Cancel Draft Order"
      title={`Cancel ${orderNo}?`}
      icon={<Ban className="text-danger h-5 w-5" aria-hidden="true" />}
      footer={
        <>
          <Button variant="secondary" disabled={busy} onClick={onClose}>
            Keep Draft
          </Button>
          <Button
            type="submit"
            form="cancel-sales-order-form"
            variant="danger"
            isLoading={busy}
          >
            Confirm Cancellation
          </Button>
        </>
      }
    >
      <form
        id="cancel-sales-order-form"
        onSubmit={(event) => void handleSubmit(onSubmit)(event)}
        noValidate
        className="flex flex-col gap-4"
      >
        <p className="text-body text-text-secondary">
          Cancelling this draft marks the order as cancelled. No stock has been
          deducted or reserved.
        </p>

        <ErrorAlert
          title={submitError?.title ?? 'Cancellation failed'}
          error={submitError}
        />

        <Select
          label="Cancellation reason (optional)"
          options={CANCEL_ORDER_REASON_OPTIONS}
          disabled={busy}
          error={errors.reason_choice?.message}
          {...register('reason_choice', {
            onChange: () => setSubmitError(null),
          })}
        />
        {custom && (
          <div className="flex flex-col gap-1">
            <Textarea
              label="Specify cancellation reason"
              placeholder="Describe why this draft order is being cancelled..."
              maxLength={CANCEL_REASON_MAX_LENGTH}
              required
              disabled={busy}
              error={errors.custom_reason?.message}
              {...register('custom_reason')}
            />
            <span
              className="text-caption text-text-muted text-right tabular-nums"
              aria-live="polite"
            >
              {customReason.length}/{CANCEL_REASON_MAX_LENGTH}
            </span>
          </div>
        )}
      </form>
    </Modal>
  );
}
