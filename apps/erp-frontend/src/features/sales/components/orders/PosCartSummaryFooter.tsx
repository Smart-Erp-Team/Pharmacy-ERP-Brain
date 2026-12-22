import { Button } from '../../../../components/ui/Button';
import { formatCurrencyAmount } from '../../schemas/salesOrderSchema';

export interface PosCartSummaryFooterProps {
  lineCount: number;
  estimatedSubtotal: number | null;
  currencyCode?: string;
  isSubmitting: boolean;
  canSubmit: boolean;
}

export function PosCartSummaryFooter({
  lineCount,
  estimatedSubtotal,
  currencyCode,
  isSubmitting,
  canSubmit,
}: PosCartSummaryFooterProps) {
  return (
    <div className="border-border flex flex-wrap items-center justify-between gap-4 border-t px-4 py-3">
      <div className="flex flex-col">
        <span className="text-caption text-text-muted uppercase">
          Estimated Subtotal ({lineCount} lines)
        </span>
        <span className="text-title text-text tabular-nums">
          {formatCurrencyAmount(estimatedSubtotal, currencyCode ?? 'EGP')}
        </span>
      </div>
      <Button
        type="submit"
        isLoading={isSubmitting}
        disabled={!canSubmit || isSubmitting}
      >
        Save Draft
      </Button>
    </div>
  );
}
