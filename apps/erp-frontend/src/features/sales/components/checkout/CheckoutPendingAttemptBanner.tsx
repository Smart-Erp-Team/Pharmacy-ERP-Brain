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
  const keyPreview = attempt.idempotencyKey.slice(0, 16);

  return (
    <Alert variant="warning" title="Pending checkout attempt detected">
      <div className="flex flex-col gap-2">
        <p>
          An earlier cash checkout attempt (key:{' '}
          <code className="text-text font-mono font-semibold">
            {keyPreview}...
          </code>
          {parsedPayload ? (
            <>
              , tendered{' '}
              <strong className="text-text">
                {formatCurrencyAmount(
                  parsedPayload.cash_tendered_amount,
                  currencyCode
                )}
              </strong>
            </>
          ) : null}
          ) did not receive a final response. Retrying with the same payment
          amount and note safely replays the stored Idempotency-Key without
          creating a duplicate invoice.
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
