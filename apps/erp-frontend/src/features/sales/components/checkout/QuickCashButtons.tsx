import { Button } from '../../../../components/ui/Button';
import { formatCurrencyAmount } from '../../schemas/salesOrderSchema';

export interface QuickCashButtonsProps {
  grandTotal: number;
  quickAmounts: readonly number[];
  currencyCode: string;
  disabled: boolean;
  onSelectAmount: (amount: number) => void;
}

const QUICK_CASH_CLASS =
  'border-border-strong bg-surface hover:bg-background text-text font-medium transition-colors duration-150';

export function QuickCashButtons({
  grandTotal,
  quickAmounts,
  currencyCode,
  disabled,
  onSelectAmount,
}: QuickCashButtonsProps) {
  return (
    <div className="flex flex-wrap items-center gap-2 tabular-nums">
      <Button
        variant="secondary"
        size="sm"
        className={QUICK_CASH_CLASS}
        disabled={disabled}
        onClick={() => onSelectAmount(grandTotal)}
      >
        Exact Amount ({formatCurrencyAmount(grandTotal, currencyCode)})
      </Button>
      {quickAmounts.map((amount) => (
        <Button
          key={amount}
          variant="secondary"
          size="sm"
          className={QUICK_CASH_CLASS}
          disabled={disabled}
          onClick={() => onSelectAmount(amount)}
        >
          {formatCurrencyAmount(amount, currencyCode)}
        </Button>
      ))}
    </div>
  );
}
