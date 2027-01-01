import type { CartPreviewTotals } from '../../../../stores/cartStore';
import { formatCurrencyAmount } from '../../schemas/salesOrderSchema';

export interface QuickPosTotalsBoxProps {
  previewTotals: CartPreviewTotals;
  currencyCode: string;
}

export function QuickPosTotalsBox({
  previewTotals,
  currencyCode,
}: QuickPosTotalsBoxProps) {
  return (
    <div className="border-border bg-background/60 flex flex-col gap-2 rounded-md border px-4 py-3.5 tabular-nums">
      <div className="text-body-sm flex items-center justify-between">
        <span className="text-text-secondary">Subtotal</span>
        <span className="text-text font-medium">
          {formatCurrencyAmount(previewTotals.subtotal, currencyCode)}
        </span>
      </div>
      <div className="text-body-sm flex items-center justify-between">
        <span className="text-text-secondary">Tax</span>
        <span className="text-text font-medium">
          {formatCurrencyAmount(previewTotals.taxTotal, currencyCode)}
        </span>
      </div>
      <div className="border-border flex items-baseline justify-between border-t pt-2.5">
        <span className="text-body text-text font-semibold">Total</span>
        <span className="text-metric text-text font-bold tracking-tight">
          {formatCurrencyAmount(previewTotals.grandTotal, currencyCode)}
        </span>
      </div>
    </div>
  );
}
