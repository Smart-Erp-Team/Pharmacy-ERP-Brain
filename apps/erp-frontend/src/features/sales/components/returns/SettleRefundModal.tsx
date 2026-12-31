import { useId } from 'react';
import { Banknote } from 'lucide-react';
import { Controller } from 'react-hook-form';
import { Alert } from '../../../../components/ui/Alert';
import { Badge } from '../../../../components/ui/Badge';
import { Button } from '../../../../components/ui/Button';
import { ErrorAlert } from '../../../../components/ui/ErrorAlert';
import { Modal } from '../../../../components/ui/Modal';
import { Textarea } from '../../../../components/ui/Textarea';
import { useSettleRefundModal } from '../../hooks/useSettleRefundModal';
import {
  SETTLE_REFUND_NOTE_MAX_LENGTH as NOTE_MAX_LENGTH,
  formatSettleAmountDisplay,
  type SettleRefundTarget,
} from '../../schemas/settleRefundSchema';
import { PosKeyHint } from '../PosKeyHint';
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
  const vm = useSettleRefundModal(target, onClose);

  return (
    <Modal
      open={open && Boolean(target)}
      closeDisabled={vm.isBusy}
      onClose={vm.handleClose}
      eyebrow="Pending Cash Refund"
      title="Pay Cash Refund"
      icon={<Banknote className="text-primary h-5 w-5" aria-hidden="true" />}
      footer={
        <>
          <Button
            variant="secondary"
            disabled={vm.isBusy}
            onClick={vm.handleClose}
          >
            <span>Cancel</span>
            <PosKeyHint ariaHidden>Esc</PosKeyHint>
          </Button>
          <Button
            type="submit"
            form={formId}
            isLoading={vm.isBusy}
            disabled={vm.isBusy}
          >
            Pay Cash Refund
          </Button>
        </>
      }
    >
      <form
        id={formId}
        onSubmit={vm.onSubmit}
        className="flex flex-col gap-4"
        noValidate
      >
        <ErrorAlert
          title={vm.serverError?.title ?? 'Could not settle cash refund'}
          error={vm.serverError}
        />
        {vm.savedNote !== null && (
          <Alert variant="info" title="Settlement unconfirmed">
            Retry with the saved note to recover the result.
          </Alert>
        )}
        <dl className="border-border bg-background/60 flex flex-col gap-3 rounded-lg border p-4 tabular-nums">
          <div className="flex flex-wrap items-baseline justify-between gap-2">
            <dt className="text-body-sm text-text-secondary font-medium">
              Amount to Settle
            </dt>
            <dd className="text-metric text-text font-bold tracking-tight">
              {formatSettleAmountDisplay(target, formatMoney)}
            </dd>
          </div>
          <div className="border-border text-body-sm flex flex-wrap items-center justify-between gap-4 border-t pt-2.5">
            <div className="flex items-center gap-1.5">
              <dt className="text-text-muted">Return No</dt>
              <dd className="text-text font-semibold">
                {target?.returnNo ?? 'Unavailable'}
              </dd>
            </div>
            <div className="flex items-center gap-1.5">
              <dt className="text-text-muted">Refund Method</dt>
              <dd>
                <Badge variant="info">Cash</Badge>
              </dd>
            </div>
          </div>
        </dl>
        <div className="flex flex-col gap-1">
          <Controller
            control={vm.form.control}
            name="note"
            render={({ field }) => (
              <Textarea
                {...field}
                data-autofocus
                label="Note (optional)"
                readOnly={vm.savedNote !== null}
                placeholder="Add an optional refund note..."
                maxLength={NOTE_MAX_LENGTH}
                disabled={vm.isBusy}
                error={vm.form.formState.errors.note?.message}
              />
            )}
          />
          <span className="text-caption text-text-muted self-end tabular-nums">
            {vm.note.length}/{NOTE_MAX_LENGTH}
          </span>
        </div>
      </form>
    </Modal>
  );
}
