import { ErrorAlert } from '../../../../components/ui/ErrorAlert';
import {
  type ErrorFeedback,
  errorFeedback,
} from '../../../../lib/api/errorFormatting';
import { useEffect, useState } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { Ban } from 'lucide-react';
import { useForm } from 'react-hook-form';
import { toast } from '../../../../lib/toast';
import { Button } from '../../../../components/ui/Button';
import { Modal } from '../../../../components/ui/Modal';
import { Textarea } from '../../../../components/ui/Textarea';
import { useCancelSalesOrderMutation } from '../../hooks/useSalesOrders';
import { applyCancelOrderApiError } from '../../schemas/salesOrderErrorMapper';
import {
  cancelSalesOrderFormSchema,
  toCancelSalesOrderPayload,
  type CancelSalesOrderFormValues,
} from '../../schemas/salesOrderSchema';

export interface CancelOrderModalProps {
  open: boolean;
  orderId: string;
  orderNo: string;
  branchId: string;
  onClose: () => void;
}

export function CancelOrderModal({
  open,
  orderId,
  orderNo,
  branchId,
  onClose,
}: CancelOrderModalProps) {
  const [submitError, setSubmitError] = useState<ErrorFeedback | null>(null);
  const cancelMutation = useCancelSalesOrderMutation();

  const {
    register,
    handleSubmit,
    setError,
    reset,
    formState: { errors, isSubmitting },
  } = useForm<CancelSalesOrderFormValues>({
    resolver: zodResolver(cancelSalesOrderFormSchema),
    defaultValues: { reason: '' },
    mode: 'onTouched',
  });

  useEffect(() => {
    if (!open) {
      reset({ reason: '' });
    }
  }, [open, reset]);

  const handleDismiss = () => {
    if (isSubmitting || cancelMutation.isPending) {
      return;
    }
    setSubmitError(null);
    reset({ reason: '' });
    onClose();
  };

  const onSubmit = async (values: CancelSalesOrderFormValues) => {
    setSubmitError(null);
    try {
      await cancelMutation.mutateAsync({
        orderId,
        branchId,
        payload: toCancelSalesOrderPayload(values),
      });
      toast.success(`Draft order ${orderNo} cancelled.`);
      reset({ reason: '' });
      onClose();
    } catch (error: unknown) {
      setSubmitError(
        errorFeedback(error, applyCancelOrderApiError(error, setError))
      );
    }
  };

  return (
    <Modal
      size="sm"
      open={open}
      onClose={handleDismiss}
      eyebrow="Cancel Draft Order"
      title={`Cancel ${orderNo}?`}
      icon={<Ban className="text-danger h-5 w-5" aria-hidden="true" />}
      footer={
        <>
          <Button
            variant="secondary"
            disabled={isSubmitting || cancelMutation.isPending}
            onClick={handleDismiss}
          >
            Keep Draft
          </Button>
          <Button
            type="submit"
            form="cancel-sales-order-form"
            variant="danger"
            isLoading={isSubmitting || cancelMutation.isPending}
            disabled={isSubmitting || cancelMutation.isPending}
          >
            Confirm Cancellation
          </Button>
        </>
      }
    >
      <form
        id="cancel-sales-order-form"
        onSubmit={handleSubmit(onSubmit)}
        noValidate
        className="flex flex-col gap-4"
      >
        <p className="text-body text-text-secondary">
          Cancelling this draft marks the order as cancelled. No stock has been
          deducted or reserved.
        </p>

        <ErrorAlert title="Cancellation failed" error={submitError} />

        <Textarea
          label="Cancellation reason (optional)"
          placeholder="e.g. Customer changed mind or duplicate draft..."
          hint="Maximum 500 characters."
          error={errors.reason?.message}
          {...register('reason')}
        />
      </form>
    </Modal>
  );
}
