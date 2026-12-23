import { Badge } from '../../../../components/ui/Badge';
import type { SalesOrder } from '../../../../types/api';
import {
  formatCurrencyAmount,
  type RepricingSummary,
} from '../../schemas/salesOrderSchema';
import { OrderRepricingAlert } from '../orders/OrderRepricingAlert';

export interface CheckoutTotalsSummaryProps {
  order: SalesOrder;
  repricing: RepricingSummary | null;
}

export function CheckoutTotalsSummary({
  order,
  repricing,
}: CheckoutTotalsSummaryProps) {
  return (
    <>
      <div className="border-border bg-background/60 grid grid-cols-3 gap-3 rounded-md border p-3 tabular-nums">
        <div className="flex flex-col gap-0.5">
          <span className="text-caption text-text-muted uppercase">
            Subtotal
          </span>
          <span className="text-body text-text font-semibold">
            {formatCurrencyAmount(
              order.estimated_subtotal,
              order.currency_code
            )}
          </span>
        </div>
        <div className="flex flex-col gap-0.5">
          <span className="text-caption text-text-muted uppercase">Tax</span>
          <span className="text-body text-text font-semibold">
            {formatCurrencyAmount(
              order.estimated_tax_total,
              order.currency_code
            )}
          </span>
        </div>
        <div className="flex flex-col gap-0.5">
          <span className="text-caption text-text-muted uppercase">
            Amount Due
          </span>
          <div className="flex flex-wrap items-center gap-1.5">
            <span className="text-title text-text">
              {formatCurrencyAmount(
                order.estimated_grand_total,
                order.currency_code
              )}
            </span>
            <Badge variant="info">Cash</Badge>
          </div>
        </div>
      </div>

      {repricing?.hasChanges ? (
        <OrderRepricingAlert repricing={repricing} />
      ) : null}
    </>
  );
}
