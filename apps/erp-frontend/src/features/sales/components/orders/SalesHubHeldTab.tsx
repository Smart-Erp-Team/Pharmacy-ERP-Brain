import { useState } from 'react';
import { Button } from '../../../../components/ui/Button';
import { Card, CardHeader } from '../../../../components/ui/Card';
import { EmptyState } from '../../../../components/ui/EmptyState';
import { ErrorAlert } from '../../../../components/ui/ErrorAlert';
import { UpdatingSurface } from '../../../../components/ui/UpdatingSurface';
import { useDelayedLoading } from '../../../../hooks/useDelayedLoading';
import { hasNextNumberedPage } from '../../../../lib/api/pagination';
import { useSalesOrdersQuery } from '../../hooks/useSalesOrders';
import { formatSalesOrderQueryError } from '../../schemas/salesOrderErrorMapper';
import { SALES_ORDERS_PAGE_SIZE } from '../../schemas/salesOrderSchema';
import { SalesHubHeldTable } from './SalesHubHeldTable';
import { SalesHubHeldTableSkeleton } from './SalesHubHeldTableSkeleton';

export interface SalesHubHeldTabProps {
  branchId: string;
  branchNameById: ReadonlyMap<string, string>;
  canResumeInPos: boolean;
  ordersPath: string;
  invoicesPath?: string;
  buildOrderDetailPath: (id: string) => string;
}

type HeldStatusToggle = 'DRAFT' | 'CANCELLED';

const ACTIVE_SEGMENT_CLASS =
  'border-border bg-surface text-text hover:bg-surface border shadow-xs transition-colors duration-150';

export function SalesHubHeldTab({
  branchId,
  branchNameById,
  canResumeInPos,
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
  const showActions = status === 'DRAFT' && canResumeInPos;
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
            className="border-border bg-background inline-flex gap-0.5 rounded-md border p-0.5"
          >
            <Button
              type="button"
              size="sm"
              variant="ghost"
              aria-pressed={status === 'DRAFT'}
              className={status === 'DRAFT' ? ACTIVE_SEGMENT_CLASS : undefined}
              onClick={() => handleToggle('DRAFT')}
            >
              Held
            </Button>
            <Button
              type="button"
              size="sm"
              variant="ghost"
              aria-pressed={status === 'CANCELLED'}
              className={
                status === 'CANCELLED' ? ACTIVE_SEGMENT_CLASS : undefined
              }
              onClick={() => handleToggle('CANCELLED')}
            >
              Cancelled
            </Button>
          </div>
        }
      />

      {ordersQuery.isPending ? (
        showSkeleton ? (
          <SalesHubHeldTableSkeleton showActions={showActions} />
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
        <SalesHubHeldTable
          items={items}
          branchNameById={branchNameById}
          showActions={showActions}
          ordersPath={ordersPath}
          invoicesPath={invoicesPath}
          buildOrderDetailPath={buildOrderDetailPath}
          page={page}
          totalCount={totalCount}
          hasNextPage={hasNextPage}
          isUpdating={isUpdating}
          isPaginationDisabled={ordersQuery.isPlaceholderData}
          onPageChange={setPage}
        />
      )}
    </Card>
  );
}
