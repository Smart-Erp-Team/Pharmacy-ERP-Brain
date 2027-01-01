import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import type { PosPendingAttemptRecord } from '../../../../lib/api/posSessionStorage';
import { parsePendingCheckoutSignature } from '../../schemas/checkoutSchema';
import { formatCurrencyAmount } from '../../schemas/salesOrderSchema';

export interface CheckoutPendingAttemptBannerProps {
  attempt: PosPendingAttemptRecord;
  currencyCode: string;
  actionLabel?: string;
  disabled?: boolean;
  onAction?: () => void;
}

export function CheckoutPendingAttemptBanner({
  attempt,
  currencyCode,
  actionLabel,
  disabled = false,
  onAction,
}: CheckoutPendingAttemptBannerProps) {
  const parsedPayload = parsePendingCheckoutSignature(attempt.signature);

  return (
    <Alert variant="warning" title="Previous payment still processing">
      <div className="flex flex-col gap-2">
        <p>
          A previous payment attempt
          {parsedPayload ? (
            <>
              {' '}
              (tendered{' '}
              <strong className="text-text">
                {formatCurrencyAmount(
                  parsedPayload.cash_tendered_amount,
                  currencyCode
                )}
              </strong>
              )
            </>
          ) : null}{' '}
          may still be processing. Click Complete Cash Checkout to safely finish
          it without charging twice.
        </p>
        {onAction && actionLabel ? (
          <div>
            <Button variant="secondary" disabled={disabled} onClick={onAction}>
              {actionLabel}
            </Button>
          </div>
        ) : null}
      </div>
    </Alert>
  );
}
