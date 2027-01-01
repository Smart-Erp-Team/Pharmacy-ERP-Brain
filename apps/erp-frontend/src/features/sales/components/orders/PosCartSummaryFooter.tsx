import { Banknote } from 'lucide-react';
import { Button } from '../../../../components/ui/Button';
import { formatCurrencyAmount } from '../../schemas/salesOrderSchema';

export interface PosCartSummaryFooterProps {
  lineCount: number;
  estimatedSubtotal: number | null;
  estimatedTax: number | null;
  estimatedTotal: number | null;
  currencyCode?: string;
  isSubmitting: boolean;
  submitIntent?: 'draft' | 'checkout';
  canSubmit: boolean;
  onSaveDraft?: () => void;
  onCreateAndCheckout?: () => void;
}

export function PosCartSummaryFooter({
  lineCount,
  estimatedSubtotal,
  estimatedTax,
  estimatedTotal,
  currencyCode,
  isSubmitting,
  submitIntent = 'draft',
  canSubmit,
  onSaveDraft,
  onCreateAndCheckout,
}: PosCartSummaryFooterProps) {
  const currency = currencyCode ?? 'EGP';
  const showCheckoutAction = Boolean(onCreateAndCheckout);
  const canCheckout =
    canSubmit &&
    !isSubmitting &&
    (estimatedTotal === null || estimatedTotal > 0);

  return (
    <div className="border-border bg-background/40 flex flex-wrap items-center justify-between gap-4 rounded-b-lg border-t px-4 py-3.5">
      <div className="flex flex-wrap items-baseline gap-6 tabular-nums">
        <div className="flex flex-col">
          <span className="text-caption text-text-muted font-medium">
            Estimated Subtotal ({lineCount} {lineCount === 1 ? 'line' : 'lines'}
            )
          </span>
          <span className="text-body text-text font-semibold">
            {formatCurrencyAmount(estimatedSubtotal, currency)}
          </span>
        </div>
        <div className="flex flex-col">
          <span className="text-caption text-text-muted font-medium">
            Estimated Tax
          </span>
          <span className="text-body text-text font-semibold">
            {formatCurrencyAmount(estimatedTax, currency)}
          </span>
        </div>
        <div className="flex flex-col">
          <span className="text-caption text-text-muted font-medium">
            Estimated Total
          </span>
          <span className="text-metric text-text font-bold tracking-tight">
            {formatCurrencyAmount(estimatedTotal, currency)}
          </span>
        </div>
      </div>
      <div className="flex flex-wrap items-center gap-2">
        <Button
          type="submit"
          data-submit-intent="draft"
          variant={showCheckoutAction ? 'secondary' : 'primary'}
          isLoading={isSubmitting && submitIntent === 'draft'}
          disabled={!canSubmit || isSubmitting}
          onClick={onSaveDraft}
        >
          Save Draft
        </Button>
        {showCheckoutAction ? (
          <Button
            type="submit"
            data-submit-intent="checkout"
            variant="primary"
            leadingIcon={<Banknote className="h-4 w-4" aria-hidden="true" />}
            isLoading={isSubmitting && submitIntent === 'checkout'}
            disabled={!canCheckout}
            title={
              estimatedTotal !== null && estimatedTotal <= 0
                ? 'Order total must be greater than zero to check out'
                : undefined
            }
            onClick={onCreateAndCheckout}
          >
            Create & Checkout
          </Button>
        ) : null}
      </div>
    </div>
  );
}
