import { useEffect, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { Card, CardHeader } from '../../../../components/ui/Card';
import type { SelectOption } from '../../../../components/ui/Select';
import { UpdatingSurface } from '../../../../components/ui/UpdatingSurface';
import { useDelayedLoading } from '../../../../hooks/useDelayedLoading';
import { hasNextNumberedPage } from '../../../../lib/api/pagination';
import { useSalesOrdersQuery } from '../../hooks/useSalesOrders';
import {
  SALES_ORDERS_PAGE_SIZE,
  parseOrderStatusFilter,
  type OrderStatusFilter,
} from '../../schemas/salesOrderSchema';
import { OrdersFilterBar } from './OrdersFilterBar';
import { OrdersHistoryStateView } from './OrdersHistoryStateView';
import { OrdersHistoryTable } from './OrdersHistoryTable';

export interface OrdersHistoryPanelProps {
  initialBranchId: string;
  showBranchFilter: boolean;
  branchOptions: readonly SelectOption[];
  branchNameById: ReadonlyMap<string, string>;
  buildOrderDetailPath: (id: string) => string;
  onVisibleRowsChange?: (rows: readonly { branch_id: string }[]) => void;
  onStartNewDraft?: () => void;
}

export function OrdersHistoryPanel({
  initialBranchId,
  showBranchFilter,
  branchOptions,
  branchNameById,
  buildOrderDetailPath,
  onVisibleRowsChange,
  onStartNewDraft,
}: OrdersHistoryPanelProps) {
  const [searchParams] = useSearchParams();
  const [branchId, setBranchId] = useState<string>(initialBranchId);
  const [status, setStatus] = useState<OrderStatusFilter>(() =>
    parseOrderStatusFilter(searchParams.get('status') ?? '')
  );
  const [fromDate, setFromDate] = useState<string>('');
  const [toDate, setToDate] = useState<string>('');
  const [page, setPage] = useState<number>(1);

  const ordersQuery = useSalesOrdersQuery({
    branch_id: branchId || undefined,
    status: status === 'ALL' ? undefined : status,
    from_date: fromDate || undefined,
    to_date: toDate || undefined,
    page,
    page_size: SALES_ORDERS_PAGE_SIZE,
  });
  const showSkeleton = useDelayedLoading(ordersQuery.isPending);
  const isUpdating = useDelayedLoading(ordersQuery.isPlaceholderData);

  const queryItems = ordersQuery.data?.items;
  const items = queryItems ?? [];
  useEffect(() => {
    if (queryItems) {
      onVisibleRowsChange?.(queryItems);
    }
  }, [queryItems, onVisibleRowsChange]);
  const totalCount = ordersQuery.data?.total_count ?? null;
  const hasNextPage = hasNextNumberedPage(ordersQuery.data);
  const hasActiveFilters =
    (showBranchFilter && branchId !== initialBranchId) ||
    status !== 'ALL' ||
    fromDate !== '' ||
    toDate !== '';

  const handleClearFilters = () => {
    setBranchId(initialBranchId);
    setStatus('ALL');
    setFromDate('');
    setToDate('');
    setPage(1);
  };

  return (
    <Card>
      <CardHeader
        title="Orders History"
        description="Server-recorded POS drafts, completed sales, and cancelled orders."
      />
      <OrdersFilterBar
        showBranchFilter={showBranchFilter}
        branchOptions={branchOptions}
        branchId={branchId}
        onBranchChange={(next) => {
          setBranchId(next);
          setPage(1);
        }}
        status={status}
        onStatusChange={(next) => {
          setStatus(next);
          setPage(1);
        }}
        fromDate={fromDate}
        onFromDateChange={(next) => {
          setFromDate(next);
          setPage(1);
        }}
        toDate={toDate}
        onToDateChange={(next) => {
          setToDate(next);
          setPage(1);
        }}
        hasActiveFilters={hasActiveFilters}
        onClearFilters={handleClearFilters}
      />
      {ordersQuery.isPending ? (
        showSkeleton ? (
          <OrdersHistoryStateView
            mode="loading"
            hasActiveFilters={hasActiveFilters}
            onRetry={() => void ordersQuery.refetch()}
            onClearFilters={handleClearFilters}
          />
        ) : (
          <div aria-busy="true" className="min-h-40" />
        )
      ) : ordersQuery.isError ? (
        <OrdersHistoryStateView
          mode="error"
          error={ordersQuery.error}
          hasActiveFilters={hasActiveFilters}
          onRetry={() => void ordersQuery.refetch()}
          onClearFilters={handleClearFilters}
        />
      ) : items.length === 0 ? (
        <UpdatingSurface isUpdating={isUpdating}>
          <OrdersHistoryStateView
            mode="empty"
            hasActiveFilters={hasActiveFilters}
            onRetry={() => void ordersQuery.refetch()}
            onClearFilters={handleClearFilters}
            onStartNewDraft={onStartNewDraft}
          />
        </UpdatingSurface>
      ) : (
        <OrdersHistoryTable
          items={items}
          branchNameById={branchNameById}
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
