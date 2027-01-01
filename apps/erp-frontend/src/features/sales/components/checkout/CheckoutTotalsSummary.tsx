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
      <div className="border-border bg-background/60 flex flex-col gap-3 rounded-lg border p-4 tabular-nums">
        <div className="flex flex-wrap items-baseline justify-between gap-2">
          <div className="flex items-center gap-2">
            <span className="text-body-sm text-text-secondary font-medium">
              Amount Due
            </span>
            <Badge variant="info">Cash</Badge>
          </div>
          <span className="text-metric text-text font-bold tracking-tight">
            {formatCurrencyAmount(
              order.estimated_grand_total,
              order.currency_code
            )}
          </span>
        </div>
        <div className="border-border text-body-sm flex flex-wrap items-center justify-between gap-4 border-t pt-2.5">
          <div className="flex items-center gap-1.5">
            <span className="text-text-muted">Subtotal</span>
            <span className="text-text font-semibold">
              {formatCurrencyAmount(
                order.estimated_subtotal,
                order.currency_code
              )}
            </span>
          </div>
          <div className="flex items-center gap-1.5">
            <span className="text-text-muted">Tax</span>
            <span className="text-text font-semibold">
              {formatCurrencyAmount(
                order.estimated_tax_total,
                order.currency_code
              )}
            </span>
          </div>
        </div>
      </div>

      {repricing?.hasChanges ? (
        <OrderRepricingAlert repricing={repricing} />
      ) : null}
    </>
  );
}
