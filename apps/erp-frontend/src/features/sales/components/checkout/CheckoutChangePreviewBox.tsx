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

  const containerTone =
    shortfallPreview !== null
      ? 'border-danger/25 bg-danger-soft/50'
      : changePreview !== null
        ? 'border-success/25 bg-success-soft/50'
        : 'border-border bg-surface';

  return (
    <div
      data-testid="checkout-change-preview"
      className={`flex items-center justify-between rounded-md border px-4 py-3 transition-colors duration-150 ${containerTone}`}
    >
      <span className="text-body text-text font-semibold">
        {shortfallPreview !== null ? 'Remaining Due' : 'Change to Return'}
      </span>
      <span
        className={`text-title font-bold tabular-nums ${shortfallPreview !== null ? 'text-danger' : 'text-success'}`}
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
