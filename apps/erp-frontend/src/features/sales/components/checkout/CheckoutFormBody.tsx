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
  type CashCheckoutFormValues,
} from '../../schemas/checkoutSchema';
import {
  formatCurrencyAmount,
  type RepricingSummary,
} from '../../schemas/salesOrderSchema';
import { CheckoutChangePreviewBox } from './CheckoutChangePreviewBox';
import { CheckoutPendingAttemptBanner } from './CheckoutPendingAttemptBanner';
import { CheckoutTotalsSummary } from './CheckoutTotalsSummary';

export interface CheckoutFormBodyProps {
  formId: string;
  order: SalesOrder;
  repricing: RepricingSummary | null;
  pendingAttempt: PosPendingAttemptRecord | null;
  errorBanner: { supportRef?: string; title: string; message: string } | null;
  form: UseFormReturn<CashCheckoutFormValues>;
  isBusy: boolean;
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
}: CheckoutFormBodyProps) {
  const {
    control,
    register,
    setValue,
    formState: { errors },
  } = form;
  const watchedPaidAmount = useWatch({ control, name: 'paid_amount' }) ?? '';
  const grandTotal = order.estimated_grand_total;
  const parsedPaid = parseValidTwoDecimalCash(watchedPaidAmount);
  const pendingPayload = pendingAttempt
    ? parsePendingCheckoutSignature(pendingAttempt.signature)
    : null;
  const canRestorePending =
    pendingPayload !== null &&
    (parsedPaid === null ||
      Math.round(parsedPaid * 100) !==
        Math.round(pendingPayload.cash_tendered_amount * 100));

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
          actionLabel={canRestorePending ? 'Restore Pending Amount' : undefined}
          disabled={isBusy}
          onAction={
            canRestorePending && pendingPayload
              ? () => fillAmount(pendingPayload.cash_tendered_amount)
              : undefined
          }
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
          label="Cash Tendered (Paid Amount)"
          type="number"
          step="0.01"
          min="0.01"
          placeholder={grandTotal.toFixed(2)}
          disabled={isBusy}
          error={errors.paid_amount?.message}
          {...register('paid_amount')}
        />
        <div>
          <Button
            variant="secondary"
            disabled={isBusy}
            onClick={() => fillAmount(grandTotal)}
          >
            Exact Amount (
            {formatCurrencyAmount(grandTotal, order.currency_code)})
          </Button>
        </div>
      </div>

      <CheckoutChangePreviewBox
        watchedPaidAmount={watchedPaidAmount}
        grandTotal={grandTotal}
        currencyCode={order.currency_code}
      />

      <Input
        label="Payment Note (optional)"
        placeholder="Optional cashier remark..."
        disabled={isBusy}
        error={errors.note?.message}
        {...register('note')}
      />
    </form>
  );
}
