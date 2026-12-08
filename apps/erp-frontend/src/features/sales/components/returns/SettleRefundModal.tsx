import { useId, useState } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { Banknote } from 'lucide-react';
import { useForm, useWatch } from 'react-hook-form';
import { toast } from 'react-toastify';
import { Alert } from '../../../../components/ui/Alert';
import { Badge } from '../../../../components/ui/Badge';
import { Button } from '../../../../components/ui/Button';
import { Modal } from '../../../../components/ui/Modal';
import { Textarea } from '../../../../components/ui/Textarea';
import { useSettleSalesReturnRefundMutation } from '../../hooks/useSalesReturns';
import {
  SETTLE_REFUND_DEFAULT_VALUES,
  SETTLE_REFUND_NOTE_MAX_LENGTH,
  applySettleRefundApiError,
  formatSettleAmountDisplay,
  formatSettleSuccessMessage,
  settleRefundSchema,
  type SettleRefundFormValues,
  type SettleRefundTarget,
} from '../../schemas/settleRefundSchema';
import { formatCurrencyAmount } from './returnDisplay';

export interface SettleRefundModalProps {
  open: boolean;
  target: SettleRefundTarget | null;
  onClose: () => void;
}

export function SettleRefundModal({
  open,
  target,
  onClose,
}: SettleRefundModalProps) {
  const formId = useId();
  const [serverError, setServerError] = useState<string | null>(null);
  const settleMutation = useSettleSalesReturnRefundMutation();
  const form = useForm<SettleRefundFormValues>({
    resolver: zodResolver(settleRefundSchema),
    defaultValues: SETTLE_REFUND_DEFAULT_VALUES,
    mode: 'onTouched',
  });

  const noteLen = (useWatch({ control: form.control, name: 'note' }) ?? '')
    .length;
  const isBusy = form.formState.isSubmitting || settleMutation.isPending;

  const handleClose = () => {
    if (isBusy) return;
    form.reset(SETTLE_REFUND_DEFAULT_VALUES);
    setServerError(null);
    onClose();
  };

  const onSubmit = form.handleSubmit(async ({ note }) => {
    if (!target || settleMutation.isPending) return;
    setServerError(null);
    try {
      const res = await settleMutation.mutateAsync({
        returnId: target.returnId,
        invoiceId: target.invoiceId,
        payload: { refund_method: 'CASH', note: note.trim() || null },
      });
      toast.success(
        formatSettleSuccessMessage(
          res.return_no,
          res.refund_amount,
          target.currencyCode,
          formatCurrencyAmount
        )
      );
      form.reset(SETTLE_REFUND_DEFAULT_VALUES);
      onClose();
    } catch (error: unknown) {
      setServerError(applySettleRefundApiError(error, form.setError));
    }
  });

  const metadata = [
    { label: 'Return No', node: target?.returnNo ?? 'Unavailable' },
    { label: 'Refund Method', node: <Badge variant="neutral">CASH</Badge> },
    {
      label: 'Amount to Settle',
      node: formatSettleAmountDisplay(target, formatCurrencyAmount),
    },
  ];

  const footer = (
    <>
      <Button variant="secondary" disabled={isBusy} onClick={handleClose}>
        Cancel
      </Button>
      <Button type="submit" form={formId} isLoading={isBusy} disabled={isBusy}>
        Confirm Cash Refund
      </Button>
    </>
  );

  return (
    <Modal
      open={open && Boolean(target)}
      onClose={handleClose}
      eyebrow="Deferred Cash Refund"
      title="Settle Cash Refund"
      icon={<Banknote className="h-5 w-5" aria-hidden="true" />}
      footer={footer}
    >
      <form
        id={formId}
        onSubmit={onSubmit}
        noValidate
        className="flex flex-col gap-4"
      >
        {serverError ? (
          <Alert variant="danger" title="Could not settle cash refund">
            {serverError}
          </Alert>
        ) : null}

        <dl className="border-border bg-background grid grid-cols-1 gap-3 rounded-md border p-3 sm:grid-cols-3">
          {metadata.map((item) => (
            <div key={item.label}>
              <dt className="text-caption text-text-muted font-semibold uppercase">
                {item.label}
              </dt>
              <dd className="text-body text-text mt-0.5 font-semibold tabular-nums">
                {item.node}
              </dd>
            </div>
          ))}
        </dl>

        <div className="flex flex-col gap-1">
          <Textarea
            label="Settlement note (optional)"
            placeholder="Optional cashier note for this cash disbursement..."
            maxLength={SETTLE_REFUND_NOTE_MAX_LENGTH}
            disabled={isBusy}
            error={form.formState.errors.note?.message}
            {...form.register('note')}
          />
          <span className="text-caption text-text-muted self-end tabular-nums">
            {noteLen}/{SETTLE_REFUND_NOTE_MAX_LENGTH}
          </span>
        </div>
      </form>
    </Modal>
  );
}
