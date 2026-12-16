import {
  calculateChangePreview,
  parseValidTwoDecimalCash,
} from '../../schemas/checkoutSchema';
import { formatCurrencyAmount } from '../../schemas/salesOrderSchema';

export interface CheckoutChangePreviewBoxProps {
  watchedPaidAmount: string;
  grandTotal: number;
  currencyCode: string;
}

export function CheckoutChangePreviewBox({
  watchedPaidAmount,
  grandTotal,
  currencyCode,
}: CheckoutChangePreviewBoxProps) {
  const parsedPaid = parseValidTwoDecimalCash(watchedPaidAmount);
  const isFullCoverage =
    parsedPaid !== null &&
    Math.round(parsedPaid * 100) >= Math.round(grandTotal * 100);
  const changePreview = isFullCoverage
    ? calculateChangePreview(parsedPaid, grandTotal)
    : null;
  const shortfallPreview =
    parsedPaid !== null && !isFullCoverage
      ? calculateChangePreview(grandTotal, parsedPaid)
      : null;

  return (
    <div
      data-testid="checkout-change-preview"
      className="border-border bg-surface flex items-center justify-between rounded-md border px-3.5 py-2.5"
    >
      <div className="flex flex-col gap-0.5">
        <span className="text-body text-text font-semibold">
          {shortfallPreview !== null ? 'Remaining Due' : 'Change Due (Preview)'}
        </span>
        <span className="text-caption text-text-muted">
          Preview only — final figures come from the server receipt.
        </span>
      </div>
      <span
        className={`text-title tabular-nums ${shortfallPreview !== null ? 'text-danger' : 'text-success'}`}
      >
        {changePreview !== null
          ? formatCurrencyAmount(changePreview, currencyCode)
          : shortfallPreview !== null
            ? formatCurrencyAmount(shortfallPreview, currencyCode)
            : '—'}
      </span>
    </div>
  );
}
