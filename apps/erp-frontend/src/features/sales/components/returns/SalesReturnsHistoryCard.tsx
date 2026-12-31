import { useState } from 'react';
import { Card, CardHeader } from '../../../../components/ui/Card';
import { Pagination } from '../../../../components/ui/Pagination';
import { TableCardFooter } from '../../../../components/ui/TableCardFooter';
import { DEFAULT_PAGE_SIZE } from '../../../../lib/api/pagination';
import { hasPermission } from '../../../../lib/auth/permissions';
import { useSalesInvoicesSummaryQuery } from '../../hooks/useSalesInvoices';
import {
  useHistoryBranchLabels,
  useSalesAccess,
} from '../../hooks/useSalesBranches';
import { useSalesReturnsHistoryFilters } from '../../hooks/useSalesReturnsHistoryFilters';
import { useSalesReturnsHistoryList } from '../../hooks/useSalesReturnsHistoryList';
import { describeSalesReturnQueryError } from '../../schemas/salesReturnErrorMapper';
import {
  buildSettleTargetFromDetail,
  canShowSettleRefundAction,
} from '../../schemas/settleRefundSchema';
import { SalesReturnsFilterBar } from './SalesReturnsFilterBar';
import { SalesReturnsSummaryBar } from './SalesReturnsSummaryBar';
import { SalesReturnsTable } from './SalesReturnsTable';
import { SettleRefundModal } from './SettleRefundModal';

export interface SalesReturnsHistoryCardProps {
  buildReturnDetailPath: (id: string) => string;
  buildInvoiceDetailPath: (id: string) => string;
}

export function SalesReturnsHistoryCard({
  buildReturnDetailPath,
  buildInvoiceDetailPath,
}: SalesReturnsHistoryCardProps) {
  const { runtime, scopes, canAccessBranch, writeBranchId, canRead } =
    useSalesAccess();
  const [settlingId, setSettlingId] = useState<string | null>(null);
  const isBranchLocal = runtime === 'BranchLocal';
  const canSettleRefund =
    isBranchLocal && hasPermission(scopes, 'return:write');
  const filters = useSalesReturnsHistoryFilters();
  const summaryQuery = useSalesInvoicesSummaryQuery(filters.summaryParams, {
    enabled: canRead,
  });
  const list = useSalesReturnsHistoryList(filters);
  const { returnsQuery, pageData, items } = list;
  const labels = useHistoryBranchLabels(
    filters.branchLabelsById,
    filters.directoryReady,
    items
  );
  const selected = settlingId
    ? items.find((item) => item.return_id === settlingId)
    : undefined;
  const isSameWriteBranch = (branchId: string) =>
    isBranchLocal &&
    canAccessBranch(branchId) &&
    Boolean(writeBranchId) &&
    branchId === writeBranchId;
  const settleTarget =
    selected &&
    isSameWriteBranch(selected.branch_id) &&
    canShowSettleRefundAction(selected.status, selected.refund_status, scopes)
      ? buildSettleTargetFromDetail(selected, summaryQuery.data?.currency_code)
      : null;
  const returnsError = returnsQuery.isError
    ? describeSalesReturnQueryError(returnsQuery.error, {
        fallbackTitle: 'Could not load sales returns',
        fallbackMessage: 'Unable to load sales returns.',
        resourceLabel: 'sales return records',
      })
    : null;
  return (
    <div className="flex flex-col gap-6">
      <SalesReturnsSummaryBar
        summaryQuery={summaryQuery}
        invoiceFilter={!!filters.searchTerm.trim()}
      />
      <Card>
        <CardHeader
          title="Returns history"
          description="Posted sales returns and cash refund status across authorized branches."
        />
        <SalesReturnsFilterBar
          showBranchFilter={filters.showBranchFilter}
          allowAll={filters.all}
          branches={filters.branches}
          branchesLoading={filters.branchesLoading}
          branchId={filters.branchFilter}
          searchTerm={filters.searchTerm}
          refundStatus={filters.refundStatusFilter}
          fromDate={filters.fromDate}
          toDate={filters.toDate}
          activeDatePreset={filters.activeDatePreset}
          hasActiveFilters={filters.hasActiveFilters}
          onBranchChange={filters.setBranchFilter}
          onSearchChange={filters.setSearchTerm}
          onRefundStatusChange={filters.setRefundStatusFilter}
          onFromDateChange={filters.setFromDate}
          onToDateChange={filters.setToDate}
          onDatePresetSelect={filters.applyDatePreset}
          onClearFilters={filters.handleClearFilters}
        />
        <SalesReturnsTable
          items={items}
          branchLabelsById={labels}
          isPending={returnsQuery.isPending}
          showSkeleton={list.showSkeleton}
          isUpdating={list.isUpdating}
          supportRef={returnsError?.supportRef}
          errorTitle={returnsError?.title}
          isRetryable={returnsError?.isRetryable}
          errorMessage={returnsError?.message ?? null}
          hasActiveFilters={filters.hasActiveFilters}
          canSettleRefund={canSettleRefund}
          isBranchLocal={isBranchLocal}
          enrolledBranchId={writeBranchId}
          onSettleRefund={(item) => {
            if (!isSameWriteBranch(item.branch_id)) return;
            setSettlingId(item.return_id);
          }}
          buildReturnDetailPath={buildReturnDetailPath}
          buildInvoiceDetailPath={buildInvoiceDetailPath}
          onRetry={() => void returnsQuery.refetch()}
          onClearFilters={filters.handleClearFilters}
        />
        {list.showPagination && pageData ? (
          <TableCardFooter>
            <Pagination
              page={filters.page}
              pageSize={pageData.page_size || DEFAULT_PAGE_SIZE}
              itemCount={pageData.total_count}
              hasNextPage={list.hasNextPage}
              isDisabled={returnsQuery.isPlaceholderData}
              onPageChange={filters.setPage}
            />
          </TableCardFooter>
        ) : null}
      </Card>
      <SettleRefundModal
        key={settleTarget?.returnId}
        open={settleTarget !== null}
        target={settleTarget}
        onClose={() => setSettlingId(null)}
      />
    </div>
  );
}
