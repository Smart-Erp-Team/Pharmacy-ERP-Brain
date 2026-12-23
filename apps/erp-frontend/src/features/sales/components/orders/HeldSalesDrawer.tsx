import { useState } from 'react';
import { Button } from '../../../../components/ui/Button';
import { EmptyState } from '../../../../components/ui/EmptyState';
import { ErrorAlert } from '../../../../components/ui/ErrorAlert';
import { Modal } from '../../../../components/ui/Modal';
import { Skeleton } from '../../../../components/ui/Skeleton';
import { getServerSupportTraceId } from '../../../../lib/api/errorFormatting';
import { formatUtcTimestamp } from '../../../../lib/dateUtils';
import { useSalesOrdersQuery } from '../../hooks/useSalesOrders';
import { formatCurrencyAmount } from '../../schemas/salesOrderSchema';
import { CancelOrderModal } from './CancelOrderModal';

export interface HeldSalesDrawerProps {
  open: boolean;
  branchId: string;
  isBusy?: boolean;
  onClose: () => void;
  onResume: (orderId: string) => void;
}

export function HeldSalesDrawer({
  open,
  branchId,
  isBusy = false,
  onClose,
  onResume,
}: HeldSalesDrawerProps) {
  const [cancelling, setCancelling] = useState<{
    orderId: string;
    orderNo: string;
  } | null>(null);
  const heldQuery = useSalesOrdersQuery(
    {
      branch_id: branchId || undefined,
      status: 'DRAFT',
      page: 1,
      page_size: 20,
    },
    { enabled: open && Boolean(branchId) }
  );
  const items = heldQuery.data?.items ?? [];

  return (
    <>
      <Modal
        open={open}
        size="lg"
        closeDisabled={isBusy}
        onClose={onClose}
        eyebrow="Branch Register"
        title="Held Sales"
        footer={
          <Button variant="secondary" onClick={onClose}>
            Close
          </Button>
        }
      >
        {heldQuery.isPending ? (
          <div className="flex flex-col gap-2">
            <Skeleton className="h-14 w-full" />
            <Skeleton className="h-14 w-full" />
          </div>
        ) : heldQuery.isError ? (
          <ErrorAlert
            title="Could not load held sales"
            error={{
              message: 'Unable to load held sales right now.',
              supportRef: getServerSupportTraceId(heldQuery.error),
            }}
            onRetry={() => void heldQuery.refetch()}
          />
        ) : items.length === 0 ? (
          <EmptyState
            title="No held sales"
            description="Sales you put on hold appear here so you can resume them anytime."
          />
        ) : (
          <ul className="divide-border border-border divide-y rounded-md border">
            {items.map((order) => (
              <li
                key={order.sales_order_id}
                className="flex flex-wrap items-center justify-between gap-3 px-4 py-3"
              >
                <div className="flex flex-col gap-0.5 tabular-nums">
                  <span className="text-body text-text font-semibold">
                    {order.order_no}
                  </span>
                  <span className="text-caption text-text-muted">
                    {order.line_count} item{order.line_count === 1 ? '' : 's'} ·{' '}
                    {formatCurrencyAmount(
                      order.estimated_grand_total,
                      order.currency_code
                    )}{' '}
                    · {formatUtcTimestamp(order.created_at)}
                  </span>
                </div>
                <div className="flex items-center gap-2">
                  <Button
                    variant="secondary"
                    size="sm"
                    disabled={isBusy}
                    onClick={() => onResume(order.sales_order_id)}
                  >
                    Resume
                  </Button>
                  <Button
                    variant="ghost"
                    size="sm"
                    disabled={isBusy}
                    onClick={() =>
                      setCancelling({
                        orderId: order.sales_order_id,
                        orderNo: order.order_no,
                      })
                    }
                  >
                    Cancel
                  </Button>
                </div>
              </li>
            ))}
          </ul>
        )}
      </Modal>

      {cancelling ? (
        <CancelOrderModal
          orderId={cancelling.orderId}
          orderNo={cancelling.orderNo}
          branchId={branchId}
          onClose={() => setCancelling(null)}
        />
      ) : null}
    </>
  );
}
