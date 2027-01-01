import { Card, CardHeader } from '../../../../components/ui/Card';
import type { SelectOption } from '../../../../components/ui/Select';
import { UpdatingSurface } from '../../../../components/ui/UpdatingSurface';
import { MAX_PAGE_SIZE } from '../../../../lib/api/pagination';
import { useOrdersHistoryPanel } from '../../hooks/useOrdersHistoryPanel';
import { SALES_ORDERS_PAGE_SIZE } from '../../schemas/salesOrderSchema';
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
  const vm = useOrdersHistoryPanel(
    initialBranchId,
    showBranchFilter,
    onVisibleRowsChange
  );

  return (
    <Card>
      <CardHeader
        title="Orders History"
        description="Server-recorded POS drafts, completed sales, and cancelled orders."
      />
      <OrdersFilterBar
        showBranchFilter={showBranchFilter}
        branchOptions={branchOptions}
        branchId={vm.branchId}
        onBranchChange={(next) => {
          vm.setBranchId(next);
          vm.setPage(1);
        }}
        searchTerm={vm.searchTerm}
        onSearchChange={(next) => {
          vm.setSearchTerm(next);
          vm.setPage(1);
        }}
        isSearchPending={vm.isSearchPending}
        searchWindowLimited={vm.searchWindowLimited}
        status={vm.status}
        onStatusChange={(next) => {
          vm.setStatus(next);
          vm.setPage(1);
        }}
        fromDate={vm.fromDate}
        onFromDateChange={(next) => {
          vm.setFromDate(next);
          vm.setPage(1);
        }}
        toDate={vm.toDate}
        onToDateChange={(next) => {
          vm.setToDate(next);
          vm.setPage(1);
        }}
        hasActiveFilters={vm.hasActiveFilters}
        onClearFilters={vm.handleClearFilters}
      />
      {vm.ordersQuery.isPending ? (
        vm.showSkeleton ? (
          <OrdersHistoryStateView
            mode="loading"
            hasActiveFilters={vm.hasActiveFilters}
            onRetry={() => void vm.ordersQuery.refetch()}
            onClearFilters={vm.handleClearFilters}
          />
        ) : (
          <div aria-busy="true" className="min-h-40" />
        )
      ) : vm.ordersQuery.isError ? (
        <OrdersHistoryStateView
          mode="error"
          error={vm.ordersQuery.error}
          hasActiveFilters={vm.hasActiveFilters}
          onRetry={() => void vm.ordersQuery.refetch()}
          onClearFilters={vm.handleClearFilters}
        />
      ) : vm.items.length === 0 ? (
        <UpdatingSurface isUpdating={vm.isUpdating}>
          <OrdersHistoryStateView
            mode="empty"
            hasActiveFilters={vm.hasActiveFilters}
            onRetry={() => void vm.ordersQuery.refetch()}
            onClearFilters={vm.handleClearFilters}
            onStartNewDraft={onStartNewDraft}
          />
        </UpdatingSurface>
      ) : (
        <OrdersHistoryTable
          items={vm.items}
          branchNameById={branchNameById}
          buildOrderDetailPath={buildOrderDetailPath}
          page={vm.isOrderSearchActive ? 1 : vm.page}
          pageSize={
            vm.isOrderSearchActive ? MAX_PAGE_SIZE : SALES_ORDERS_PAGE_SIZE
          }
          totalCount={vm.totalCount}
          hasNextPage={vm.hasNextPage}
          isUpdating={vm.isUpdating}
          isPaginationDisabled={vm.ordersQuery.isPlaceholderData}
          onPageChange={vm.setPage}
        />
      )}
    </Card>
  );
}
