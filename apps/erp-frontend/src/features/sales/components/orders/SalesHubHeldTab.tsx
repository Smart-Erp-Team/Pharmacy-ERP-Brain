import { Eye, ShoppingCart } from 'lucide-react';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { Button } from '../../../../components/ui/Button';
import { Card, CardHeader } from '../../../../components/ui/Card';
import { EmptyState } from '../../../../components/ui/EmptyState';
import { ErrorAlert } from '../../../../components/ui/ErrorAlert';
import { Pagination } from '../../../../components/ui/Pagination';
import { Skeleton } from '../../../../components/ui/Skeleton';
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../../components/ui/Table';
import { UpdatingSurface } from '../../../../components/ui/UpdatingSurface';
import { useDelayedLoading } from '../../../../hooks/useDelayedLoading';
import { hasNextNumberedPage } from '../../../../lib/api/pagination';
import { formatUtcTimestamp } from '../../../../lib/dateUtils';
import { formatFallbackEntityLabel } from '../../../../lib/formatters/copyHelpers';
import { createDetailReturnState } from '../../../../lib/navigationState';
import { useSalesOrdersQuery } from '../../hooks/useSalesOrders';
import { formatSalesOrderQueryError } from '../../schemas/salesOrderErrorMapper';
import {
  SALES_ORDERS_PAGE_SIZE,
  formatCurrencyAmount,
} from '../../schemas/salesOrderSchema';
import {
  SalesRowActionsPopover,
  type SalesRowActionItem,
} from '../SalesRowActionsPopover';

export interface SalesHubHeldTabProps {
  branchId: string;
  branchNameById: ReadonlyMap<string, string>;
  canResumeInPos: boolean;
  isCloudViewOnly?: boolean;
  ordersPath: string;
  invoicesPath?: string;
  buildOrderDetailPath: (id: string) => string;
}

type HeldStatusToggle = 'DRAFT' | 'CANCELLED';

export function SalesHubHeldTab({
  branchId,
  branchNameById,
  canResumeInPos,
  isCloudViewOnly = false,
  ordersPath,
  invoicesPath,
  buildOrderDetailPath,
}: SalesHubHeldTabProps) {
  const [status, setStatus] = useState<HeldStatusToggle>('DRAFT');
  const [page, setPage] = useState(1);

  const ordersQuery = useSalesOrdersQuery({
    branch_id: branchId || undefined,
    status,
    page,
    page_size: SALES_ORDERS_PAGE_SIZE,
  });
  const showSkeleton = useDelayedLoading(ordersQuery.isPending);
  const isUpdating = useDelayedLoading(ordersQuery.isPlaceholderData);
  const items = ordersQuery.data?.items ?? [];
  const totalCount = ordersQuery.data?.total_count ?? null;
  const hasNextPage = hasNextNumberedPage(ordersQuery.data);
  const errorView = ordersQuery.isError
    ? formatSalesOrderQueryError(ordersQuery.error, 'Could not load orders')
    : null;

  const handleToggle = (next: HeldStatusToggle) => {
    if (next === status) return;
    setStatus(next);
    setPage(1);
  };

  return (
    <Card>
      <CardHeader
        title="Held & Cancelled Sales"
        description="Resume sales left on hold or review cancelled orders."
        action={
          <div
            role="group"
            aria-label="Filter order status"
            className="border-border bg-background inline-flex rounded-md border p-0.5"
          >
            <Button
              type="button"
              size="sm"
              variant={status === 'DRAFT' ? 'primary' : 'ghost'}
              aria-pressed={status === 'DRAFT'}
              onClick={() => handleToggle('DRAFT')}
            >
              Held
            </Button>
            <Button
              type="button"
              size="sm"
              variant={status === 'CANCELLED' ? 'primary' : 'ghost'}
              aria-pressed={status === 'CANCELLED'}
              onClick={() => handleToggle('CANCELLED')}
            >
              Cancelled
            </Button>
          </div>
        }
      />

      {ordersQuery.isPending ? (
        showSkeleton ? (
          <div className="flex flex-col gap-2 p-5">
            <Skeleton className="h-10 w-full" />
            <Skeleton className="h-10 w-full" />
          </div>
        ) : (
          <div aria-busy="true" className="min-h-40" />
        )
      ) : errorView ? (
        <div className="p-5">
          <ErrorAlert
            title={errorView.title}
            error={{
              title: errorView.title,
              message: errorView.message,
              supportRef: errorView.supportRef,
              isRetryable: errorView.retryable,
            }}
            onRetry={
              errorView.retryable ? () => void ordersQuery.refetch() : undefined
            }
          />
        </div>
      ) : items.length === 0 ? (
        <UpdatingSurface isUpdating={isUpdating}>
          <EmptyState
            title={status === 'DRAFT' ? 'No held sales' : 'No cancelled sales'}
            description={
              status === 'DRAFT'
                ? 'Sales put on hold at the POS register will appear here.'
                : 'Cancelled sales will appear here for reference.'
            }
          />
        </UpdatingSurface>
      ) : (
        <>
          <UpdatingSurface isUpdating={isUpdating}>
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead>Order No</TableHead>
                  <TableHead>Branch</TableHead>
                  <TableHead numeric>Items</TableHead>
                  <TableHead>Created</TableHead>
                  <TableHead numeric>Total</TableHead>
                  <TableHead alignRight>Actions</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {items.map((order) => {
                  const fallback = formatFallbackEntityLabel(
                    'branch',
                    order.branch_id
                  );
                  const branchLabel =
                    branchNameById.get(order.branch_id) ?? fallback.label;
                  const detailPath = buildOrderDetailPath(order.sales_order_id);
                  const detailState = createDetailReturnState(
                    `${invoicesPath ?? ordersPath}?tab=held`,
                    'Back to Held & Cancelled'
                  );
                  const menuItems: SalesRowActionItem[] = [
                    ...(status === 'DRAFT'
                      ? [
                          {
                            key: 'resume',
                            label: 'Resume in POS',
                            icon: (
                              <ShoppingCart
                                className="h-3.5 w-3.5"
                                aria-hidden="true"
                              />
                            ),
                            to: canResumeInPos
                              ? `${ordersPath}?resume=${encodeURIComponent(order.sales_order_id)}`
                              : undefined,
                            disabled: !canResumeInPos,
                            hint: !canResumeInPos
                              ? isCloudViewOnly
                                ? 'Available on Branch Terminal'
                                : 'Requires sales write access'
                              : undefined,
                          },
                        ]
                      : []),
                    {
                      key: 'details',
                      label: 'View Full Details',
                      icon: <Eye className="h-3.5 w-3.5" aria-hidden="true" />,
                      to: detailPath,
                      state: detailState,
                    },
                  ];
                  return (
                    <TableRow key={order.sales_order_id}>
                      <TableCell className="font-mono font-semibold">
                        <Link
                          to={detailPath}
                          state={detailState}
                          className="text-primary hover:underline"
                        >
                          {order.order_no}
                        </Link>
                      </TableCell>
                      <TableCell className="text-text-secondary">
                        {branchLabel}
                      </TableCell>
                      <TableCell numeric className="tabular-nums">
                        {order.line_count}
                      </TableCell>
                      <TableCell className="text-text-secondary tabular-nums">
                        {formatUtcTimestamp(order.created_at)}
                      </TableCell>
                      <TableCell
                        numeric
                        className="font-sans font-semibold tabular-nums"
                      >
                        {formatCurrencyAmount(
                          order.estimated_grand_total,
                          order.currency_code
                        )}
                      </TableCell>
                      <TableCell className="text-right">
                        <SalesRowActionsPopover
                          triggerAriaLabel={`Actions for order ${order.order_no}`}
                          items={menuItems}
                        />
                      </TableCell>
                    </TableRow>
                  );
                })}
              </TableBody>
            </Table>
          </UpdatingSurface>
          <div className="border-border border-t px-4 py-3">
            <Pagination
              page={page}
              pageSize={SALES_ORDERS_PAGE_SIZE}
              itemCount={totalCount}
              hasNextPage={hasNextPage}
              isDisabled={ordersQuery.isPlaceholderData}
              onPageChange={setPage}
            />
          </div>
        </>
      )}
    </Card>
  );
}
