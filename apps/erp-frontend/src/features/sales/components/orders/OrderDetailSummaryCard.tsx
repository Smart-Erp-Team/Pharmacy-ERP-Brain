import { Ban, Banknote } from 'lucide-react';
import { Button } from '../../../../components/ui/Button';
import { Card, CardHeader } from '../../../../components/ui/Card';
import type { SalesOrder } from '../../../../types/api';
import {
  formatCurrencyAmount,
  formatOrderTimestamp,
} from '../../schemas/salesOrderSchema';
import { PosKeyHint } from '../PosKeyHint';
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
      <dl className="text-body flex flex-col gap-3 p-4">
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-secondary">Branch</dt>
          <dd className="text-text text-right font-semibold">{branchLabel}</dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-secondary">Created By</dt>
          <dd className="text-text text-right font-semibold">{creatorLabel}</dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-secondary">Created At</dt>
          <dd className="text-text text-right tabular-nums">
            {formatOrderTimestamp(order.created_at)}
          </dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-secondary">Completed At</dt>
          <dd className="text-text text-right tabular-nums">
            {order.completed_at
              ? formatOrderTimestamp(order.completed_at)
              : 'Not completed'}
          </dd>
        </div>
      </dl>

      <dl className="border-border bg-background/50 text-body flex flex-col gap-2.5 border-t px-4 py-3 tabular-nums">
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-secondary">Subtotal</dt>
          <dd className="text-text font-semibold">
            {formatCurrencyAmount(
              order.estimated_subtotal,
              order.currency_code
            )}
          </dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-secondary">Discount</dt>
          <dd className="text-text font-semibold">
            {formatCurrencyAmount(
              order.estimated_discount_total,
              order.currency_code
            )}
          </dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-secondary">Tax</dt>
          <dd className="text-text font-semibold">
            {formatCurrencyAmount(
              order.estimated_tax_total,
              order.currency_code
            )}
          </dd>
        </div>
        <div className="border-border flex items-baseline justify-between gap-3 border-t pt-2.5">
          <dt className="text-text font-semibold">Grand Total</dt>
          <dd className="text-metric text-text font-bold tracking-tight">
            {formatCurrencyAmount(
              order.estimated_grand_total,
              order.currency_code
            )}
          </dd>
        </div>
      </dl>

      {isDraftWritable ? (
        <div className="border-border flex flex-col gap-2.5 border-t px-4 py-3.5">
          <span className="text-caption text-text-secondary inline-flex flex-wrap items-center gap-1">
            {hasUnsavedLineEdits ? (
              'Save line changes first to confirm updated server pricing before checkout.'
            ) : !hasPositiveTotal ? (
              'Order total must be greater than zero to check out.'
            ) : (
              <>
                <span>Ready for full cash settlement — press</span>
                <PosKeyHint ariaHidden>F2</PosKeyHint>
                <span>to open checkout.</span>
              </>
            )}
          </span>
          <Button
            fullWidth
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
          <Button
            fullWidth
            variant="danger"
            leadingIcon={<Ban className="h-4 w-4" aria-hidden="true" />}
            onClick={onOpenCancelModal}
          >
            Cancel Draft
          </Button>
        </div>
      ) : null}
    </Card>
  );
}
