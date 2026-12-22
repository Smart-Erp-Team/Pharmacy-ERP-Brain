import { getServerSupportTraceId } from '../../../../lib/api/errorFormatting';
import { useState } from 'react';
import { Card, CardHeader } from '../../../../components/ui/Card';
import { Pagination } from '../../../../components/ui/Pagination';
import { useDelayedLoading } from '../../../../hooks/useDelayedLoading';
import {
  DEFAULT_PAGE_SIZE,
  hasNextNumberedPage,
} from '../../../../lib/api/pagination';
import { hasPermission } from '../../../../lib/auth/permissions';
import { useSalesInvoicesSummaryQuery } from '../../hooks/useSalesInvoices';
import {
  useHistoryBranchLabels,
  useSalesAccess,
} from '../../hooks/useSalesBranches';
import { useSalesReturnsQuery } from '../../hooks/useSalesReturns';
import { useSalesReturnsHistoryFilters } from '../../hooks/useSalesReturnsHistoryFilters';
import { formatSalesReturnQueryError } from '../../schemas/salesReturnErrorMapper';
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
  const { runtime, scopes, canAccessBranch, writeBranchId } = useSalesAccess();
  const [settlingId, setSettlingId] = useState<string | null>(null);
  const canSettleRefund = hasPermission(scopes, 'return:write');
  const isBranchLocal = runtime === 'BranchLocal';
  const filters = useSalesReturnsHistoryFilters();
  const summaryQuery = useSalesInvoicesSummaryQuery(filters.summaryParams);
  const returnsQuery = useSalesReturnsQuery(filters.queryParams, {
    enabled: !filters.invalidInvoiceId,
  });
  const showSkeleton = useDelayedLoading(returnsQuery.isPending);
  const isUpdating = useDelayedLoading(returnsQuery.isPlaceholderData);
  const rawItems = filters.invalidInvoiceId
    ? []
    : (returnsQuery.data?.items ?? []);
  const items =
    filters.refundStatusFilter === 'ALL'
      ? rawItems
      : rawItems.filter(
          (item) => item.refund_status === filters.refundStatusFilter
        );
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
  const pageData = returnsQuery.data;
  const hasNextPage = hasNextNumberedPage(pageData);
  const showPagination =
    !filters.invalidInvoiceId &&
    filters.refundStatusFilter === 'ALL' &&
    !returnsQuery.isPending &&
    !returnsQuery.isError &&
    pageData !== undefined &&
    (items.length > 0 || filters.page > 1 || hasNextPage);
  return (
    <div className="flex flex-col gap-6">
      <SalesReturnsSummaryBar
        summaryQuery={summaryQuery}
        invoiceFilter={!!filters.invoiceIdFilter.trim()}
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
          invoiceId={filters.invoiceIdFilter}
          invalidInvoiceId={filters.invalidInvoiceId}
          refundStatus={filters.refundStatusFilter}
          fromDate={filters.fromDate}
          toDate={filters.toDate}
          activeDatePreset={filters.activeDatePreset}
          hasActiveFilters={filters.hasActiveFilters}
          onBranchChange={filters.setBranchFilter}
          onInvoiceIdChange={filters.setInvoiceIdFilter}
          onRefundStatusChange={filters.setRefundStatusFilter}
          onFromDateChange={filters.setFromDate}
          onToDateChange={filters.setToDate}
          onDatePresetSelect={filters.applyDatePreset}
          onClearFilters={filters.handleClearFilters}
        />
        {!filters.invalidInvoiceId && (
          <SalesReturnsTable
            items={items}
            branchLabelsById={labels}
            isPending={returnsQuery.isPending}
            showSkeleton={showSkeleton}
            isUpdating={isUpdating}
            supportRef={getServerSupportTraceId(returnsQuery.error)}
            errorMessage={
              returnsQuery.isError
                ? formatSalesReturnQueryError(
                    returnsQuery.error,
                    'Unable to load sales returns.'
                  )
                : null
            }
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
        )}
        {showPagination ? (
          <Pagination
            className="border-border border-t px-4 py-3"
            page={filters.page}
            pageSize={pageData.page_size || DEFAULT_PAGE_SIZE}
            itemCount={pageData.total_count}
            hasNextPage={hasNextPage}
            isDisabled={returnsQuery.isPlaceholderData}
            onPageChange={filters.setPage}
          />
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
