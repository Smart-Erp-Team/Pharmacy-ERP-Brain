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
    <div className="border-border bg-background/50 text-body flex flex-col gap-1.5 rounded-md border p-3 tabular-nums">
      <div className="flex items-center justify-between">
        <span className="text-text-secondary">Subtotal</span>
        <span>
          {formatCurrencyAmount(previewTotals.subtotal, currencyCode)}
        </span>
      </div>
      <div className="flex items-center justify-between">
        <span className="text-text-secondary">Tax</span>
        <span>
          {formatCurrencyAmount(previewTotals.taxTotal, currencyCode)}
        </span>
      </div>
      <div className="border-border flex items-center justify-between border-t pt-2">
        <span className="text-text font-semibold">Total</span>
        <span className="text-title text-text font-bold">
          {formatCurrencyAmount(previewTotals.grandTotal, currencyCode)}
        </span>
      </div>
    </div>
  );
}
