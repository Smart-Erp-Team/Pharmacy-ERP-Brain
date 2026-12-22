import { Ban, Banknote } from 'lucide-react';
import { Button } from '../../../../components/ui/Button';
import { Card, CardHeader } from '../../../../components/ui/Card';
import type { SalesOrder } from '../../../../types/api';
import {
  formatCurrencyAmount,
  formatOrderTimestamp,
} from '../../schemas/salesOrderSchema';
import { OrderStatusBadge } from './OrderStatusBadge';

export interface OrderDetailSummaryCardProps {
  order: SalesOrder;
  branchLabel: string;
  canWrite: boolean;
  hasUnsavedLineEdits?: boolean;
  onOpenCancelModal: () => void;
  onOpenCheckoutModal?: () => void;
}

export function OrderDetailSummaryCard({
  order,
  branchLabel,
  canWrite,
  hasUnsavedLineEdits = false,
  onOpenCancelModal,
  onOpenCheckoutModal,
}: OrderDetailSummaryCardProps) {
  const isDraftWritable = order.order_status === 'DRAFT' && canWrite;
  const hasPositiveTotal = order.estimated_grand_total > 0;
  const checkoutDisabled = hasUnsavedLineEdits || !hasPositiveTotal;
  const creatorLabel =
    order.created_by_employee_name?.trim() ||
    `Employee ${order.created_by_employee_id.slice(0, 8)}`;

  return (
    <Card>
      <CardHeader
        title="Order Summary"
        description="Authoritative server-computed order metadata and financial totals."
        action={<OrderStatusBadge status={order.order_status} />}
      />
      <div className="grid grid-cols-1 gap-4 p-4 md:grid-cols-2 lg:grid-cols-4">
        <div className="flex flex-col gap-1">
          <span className="text-caption text-text-muted uppercase">Branch</span>
          <span className="text-body text-text font-semibold">
            {branchLabel}
          </span>
        </div>
        <div className="flex flex-col gap-1">
          <span className="text-caption text-text-muted uppercase">
            Created By
          </span>
          <span className="text-body text-text font-semibold">
            {creatorLabel}
          </span>
        </div>
        <div className="flex flex-col gap-1">
          <span className="text-caption text-text-muted uppercase">
            Created At
          </span>
          <span className="text-body text-text">
            {formatOrderTimestamp(order.created_at)}
          </span>
        </div>
        <div className="flex flex-col gap-1">
          <span className="text-caption text-text-muted uppercase">
            Completed At
          </span>
          <span className="text-body text-text">
            {order.completed_at
              ? formatOrderTimestamp(order.completed_at)
              : 'Not completed'}
          </span>
        </div>
      </div>

      <div className="border-border bg-background/50 grid grid-cols-2 gap-4 border-t px-4 py-3 tabular-nums md:grid-cols-4">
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
          <span className="text-caption text-text-muted uppercase">
            Discount
          </span>
          <span className="text-body text-text font-semibold">
            {formatCurrencyAmount(
              order.estimated_discount_total,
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
            Grand Total
          </span>
          <span className="text-title text-text">
            {formatCurrencyAmount(
              order.estimated_grand_total,
              order.currency_code
            )}
          </span>
        </div>
      </div>

      {isDraftWritable ? (
        <div className="border-border flex flex-wrap items-center justify-between gap-3 border-t px-4 py-3">
          <span className="text-body-sm text-text-secondary">
            {hasUnsavedLineEdits
              ? 'Save line changes first to confirm updated server pricing before checkout.'
              : !hasPositiveTotal
                ? 'Order total must be greater than zero to check out.'
                : 'Ready for full cash settlement (press F2 to open checkout).'}
          </span>
          <div className="flex flex-wrap items-center gap-2">
            <Button
              variant="danger"
              leadingIcon={<Ban className="h-4 w-4" aria-hidden="true" />}
              onClick={onOpenCancelModal}
            >
              Cancel Draft
            </Button>
            <Button
              disabled={checkoutDisabled}
              title={
                !hasPositiveTotal
                  ? 'Order total must be greater than zero to check out'
                  : undefined
              }
              leadingIcon={<Banknote className="h-4 w-4" aria-hidden="true" />}
              onClick={onOpenCheckoutModal}
            >
              Proceed to Cash Checkout
            </Button>
          </div>
        </div>
      ) : null}
    </Card>
  );
}
