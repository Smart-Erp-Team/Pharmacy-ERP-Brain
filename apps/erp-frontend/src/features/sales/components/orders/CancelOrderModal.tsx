import { Ban } from 'lucide-react';
import { Button } from '../../../../components/ui/Button';
import { ErrorAlert } from '../../../../components/ui/ErrorAlert';
import { Modal } from '../../../../components/ui/Modal';
import { Select } from '../../../../components/ui/Select';
import { Textarea } from '../../../../components/ui/Textarea';
import { useCancelOrderForm } from '../../hooks/useCancelOrderForm';
import {
  CANCEL_ORDER_REASON_OPTIONS,
  CANCEL_REASON_MAX_LENGTH,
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
  const {
    form: {
      register,
      handleSubmit,
      formState: { errors },
    },
    submitError,
    setSubmitError,
    custom,
    customReason,
    busy,
    onSubmit,
  } = useCancelOrderForm(orderId, orderNo, branchId, onClose);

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
            Cancel Draft Order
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
          data-autofocus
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
