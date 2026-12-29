import type { FormEventHandler } from 'react';
import { useWatch, type UseFormReturn } from 'react-hook-form';
import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import { Input } from '../../../../components/ui/Input';
import type { PosPendingAttemptRecord } from '../../../../lib/api/posSessionStorage';
import type { SalesOrder } from '../../../../types/api';
import {
  parsePendingCheckoutSignature,
  parseValidTwoDecimalCash,
  quickCashAmounts,
  resolveCheckoutNote,
  type CashCheckoutFormValues,
} from '../../schemas/checkoutSchema';
import {
  formatCurrencyAmount,
  type RepricingSummary,
} from '../../schemas/salesOrderSchema';
import { CheckoutChangePreviewBox } from './CheckoutChangePreviewBox';
import { CheckoutNoteFields } from './CheckoutNoteFields';
import { CheckoutPendingAttemptBanner } from './CheckoutPendingAttemptBanner';
import { CheckoutTotalsSummary } from './CheckoutTotalsSummary';

export interface CheckoutBanner {
  title: string;
  supportRef?: string;
  message: string;
}

export interface CheckoutFormBodyProps {
  formId: string;
  order: SalesOrder;
  repricing: RepricingSummary | null;
  pendingAttempt: PosPendingAttemptRecord | null;
  errorBanner: CheckoutBanner | null;
  form: UseFormReturn<CashCheckoutFormValues>;
  isBusy: boolean;
  onRestore: () => void;
  onSubmit: FormEventHandler<HTMLFormElement>;
}

export function CheckoutFormBody({
  formId,
  order,
  repricing,
  pendingAttempt,
  errorBanner,
  form,
  isBusy,
  onSubmit,
  onRestore,
}: CheckoutFormBodyProps) {
  const { control, register, setValue, formState } = form;
  const [watchedPaidAmount, noteChoice, note] = useWatch({
    control,
    name: ['paid_amount', 'note_choice', 'note'],
  });
  const grandTotal = order.estimated_grand_total;
  const quickAmounts = quickCashAmounts(grandTotal, order.currency_code);
  const pendingPayload =
    pendingAttempt && parsePendingCheckoutSignature(pendingAttempt.signature);
  const currentNote = resolveCheckoutNote({ note_choice: noteChoice, note });
  const canRestorePending =
    pendingPayload &&
    (currentNote !== (pendingPayload.note ?? '') ||
      parseValidTwoDecimalCash(watchedPaidAmount) !==
        pendingPayload.cash_tendered_amount);
  const fillAmount = (amount: number) =>
    setValue('paid_amount', amount.toFixed(2), {
      shouldValidate: true,
      shouldDirty: true,
    });

  return (
    <form
      id={formId}
      onSubmit={onSubmit}
      noValidate
      className="flex flex-col gap-4"
    >
      <CheckoutTotalsSummary order={order} repricing={repricing} />
      {pendingAttempt ? (
        <CheckoutPendingAttemptBanner
          attempt={pendingAttempt}
          currencyCode={order.currency_code}
          actionLabel={
            canRestorePending ? 'Restore Pending Amount & Note' : undefined
          }
          disabled={isBusy}
          onAction={onRestore}
        />
      ) : null}
      {errorBanner ? (
        <Alert
          variant="danger"
          title={errorBanner.title}
          supportRef={errorBanner.supportRef}
        >
          {errorBanner.message}
        </Alert>
      ) : null}
      <div className="flex flex-col gap-2">
        <Input
          data-autofocus
          required
          label="Amount Received"
          type="number"
          inputMode="decimal"
          suffix={order.currency_code}
          step="0.01"
          min="0.01"
          placeholder={grandTotal.toFixed(2)}
          disabled={isBusy}
          error={formState.errors.paid_amount?.message}
          {...register('paid_amount')}
        />
        <div className="flex flex-wrap items-center gap-2 tabular-nums">
          <Button
            variant="secondary"
            size="sm"
            disabled={isBusy}
            onClick={() => fillAmount(grandTotal)}
          >
            Exact Amount (
            {formatCurrencyAmount(grandTotal, order.currency_code)})
          </Button>
          {quickAmounts.map((amount) => (
            <Button
              key={amount}
              variant="secondary"
              size="sm"
              disabled={isBusy}
              onClick={() => fillAmount(amount)}
            >
              {formatCurrencyAmount(amount, order.currency_code)}
            </Button>
          ))}
        </div>
      </div>
      <CheckoutChangePreviewBox
        watchedPaidAmount={watchedPaidAmount}
        grandTotal={grandTotal}
        currencyCode={order.currency_code}
      />
      <CheckoutNoteFields
        form={form}
        noteChoice={noteChoice}
        isBusy={isBusy}
        defaultExpanded={Boolean(noteChoice) || Boolean(pendingPayload?.note)}
      />
    </form>
  );
}
