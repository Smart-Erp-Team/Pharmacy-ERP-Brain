import { useEffect, useId, useState } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { Banknote } from 'lucide-react';
import { Controller, useForm, useWatch } from 'react-hook-form';
import { Alert } from '../../../../components/ui/Alert';
import { Badge } from '../../../../components/ui/Badge';
import { Button } from '../../../../components/ui/Button';
import { ErrorAlert } from '../../../../components/ui/ErrorAlert';
import { Modal } from '../../../../components/ui/Modal';
import { Textarea } from '../../../../components/ui/Textarea';
import { type ErrorFeedback } from '../../../../lib/api/errorFormatting';
import { pendingRefundNote } from '../../hooks/useSalesReturns';
import { useSettleRefundSubmit } from '../../hooks/useSettleRefundForm';
import {
  SETTLE_REFUND_DEFAULT_VALUES,
  SETTLE_REFUND_NOTE_MAX_LENGTH as NOTE_MAX_LENGTH,
  formatSettleAmountDisplay,
  settleRefundSchema,
  type SettleRefundFormValues,
  type SettleRefundTarget,
} from '../../schemas/settleRefundSchema';
import { formatCurrencyAmount as formatMoney } from './returnDisplay';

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
  const [serverError, setServerError] = useState<ErrorFeedback | null>(null);
  const { isPending, submitSettlement } = useSettleRefundSubmit();
  const targetBranchId = target?.branchId ?? '';
  const targetReturnId = target?.returnId ?? '';
  const [savedNote, setSavedNote] = useState(() => pendingRefundNote(target));
  const form = useForm<SettleRefundFormValues>({
    resolver: zodResolver(settleRefundSchema),
    defaultValues: { note: savedNote ?? '' },
    mode: 'onTouched',
  });
  const { reset, setFocus } = form;
  useEffect(() => {
    const nextSaved =
      targetBranchId && targetReturnId
        ? pendingRefundNote({
            branchId: targetBranchId,
            returnId: targetReturnId,
          })
        : null;
    reset({ note: nextSaved ?? '' });
  }, [targetBranchId, targetReturnId, reset]);

  const note = useWatch({ control: form.control, name: 'note' });
  const isBusy = form.formState.isSubmitting || isPending;
  useEffect(() => {
    if (!isBusy && serverError) setFocus('note');
  }, [isBusy, serverError, setFocus]);

  const handleClose = () => {
    if (isBusy) return;
    form.reset(SETTLE_REFUND_DEFAULT_VALUES);
    setServerError(null);
    onClose();
  };

  const onSubmit = form.handleSubmit(async ({ note: noteValue }) => {
    if (!target || isBusy) return;
    setServerError(null);
    const error = await submitSettlement(
      target,
      noteValue,
      form.setError,
      setSavedNote,
      onClose
    );
    if (error) setServerError(error);
  });

  const metadata = [
    { label: 'Return No', node: target?.returnNo ?? 'Unavailable' },
    { label: 'Refund Method', node: <Badge variant="info">Cash</Badge> },
    {
      label: 'Amount to Settle',
      node: formatSettleAmountDisplay(target, formatMoney),
    },
  ];

  return (
    <Modal
      open={open && Boolean(target)}
      closeDisabled={isBusy}
      onClose={handleClose}
      eyebrow="Pending Cash Refund"
      title="Pay Cash Refund"
      icon={<Banknote className="h-5 w-5" aria-hidden="true" />}
      footer={
        <>
          <Button variant="secondary" disabled={isBusy} onClick={handleClose}>
            Cancel
          </Button>
          <Button
            type="submit"
            form={formId}
            isLoading={isBusy}
            disabled={isBusy}
          >
            Pay Cash Refund
          </Button>
        </>
      }
    >
      <form
        id={formId}
        onSubmit={onSubmit}
        className="flex flex-col gap-4"
        noValidate
      >
        <ErrorAlert
          title={serverError?.title ?? 'Could not settle cash refund'}
          error={serverError}
        />
        {savedNote !== null && (
          <Alert variant="info" title="Settlement unconfirmed">
            Retry with the saved note to recover the result.
          </Alert>
        )}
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
          <Controller
            control={form.control}
            name="note"
            render={({ field }) => (
              <Textarea
                {...field}
                data-autofocus
                label="Note (optional)"
                readOnly={savedNote !== null}
                placeholder="Add an optional refund note..."
                maxLength={NOTE_MAX_LENGTH}
                disabled={isBusy}
                error={form.formState.errors.note?.message}
              />
            )}
          />
          <span className="text-caption text-text-muted self-end tabular-nums">
            {note.length}/{NOTE_MAX_LENGTH}
          </span>
        </div>
      </form>
    </Modal>
  );
}
