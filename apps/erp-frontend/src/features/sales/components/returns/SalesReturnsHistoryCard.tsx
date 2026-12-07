import { Card, CardHeader } from '../../../../components/ui/Card';
import { Pagination } from '../../../../components/ui/Pagination';
import { useDelayedLoading } from '../../../../hooks/useDelayedLoading';
import {
  DEFAULT_PAGE_SIZE,
  hasNextNumberedPage,
} from '../../../../lib/api/pagination';
import { useSalesReturnsQuery } from '../../hooks/useSalesReturns';
import { useSalesReturnsHistoryFilters } from '../../hooks/useSalesReturnsHistoryFilters';
import { formatSalesReturnQueryError } from '../../schemas/salesReturnErrorMapper';
import { SalesReturnsFilterBar } from './SalesReturnsFilterBar';
import { SalesReturnsTable } from './SalesReturnsTable';

export interface SalesReturnsHistoryCardProps {
  showBranchFilter: boolean;
  effectiveBranchId: string;
  buildReturnDetailPath: (id: string) => string;
  buildInvoiceDetailPath: (id: string) => string;
}

export function SalesReturnsHistoryCard({
  showBranchFilter,
  effectiveBranchId,
  buildReturnDetailPath,
  buildInvoiceDetailPath,
}: SalesReturnsHistoryCardProps) {
  const {
    branchFilter,
    setBranchFilter,
    invoiceIdFilter,
    setInvoiceIdFilter,
    fromDate,
    setFromDate,
    toDate,
    setToDate,
    page,
    setPage,
    branches,
    branchesLoading,
    branchLabelsById,
    hasActiveFilters,
    handleClearFilters,
    queryParams,
  } = useSalesReturnsHistoryFilters(showBranchFilter, effectiveBranchId);

  const returnsQuery = useSalesReturnsQuery(queryParams);
  const showSkeleton = useDelayedLoading(returnsQuery.isPending);
  const isUpdating = useDelayedLoading(returnsQuery.isPlaceholderData);

  const items = returnsQuery.data?.items ?? [];
  const pageData = returnsQuery.data;
  const hasNextPage = hasNextNumberedPage(pageData);
  const showPagination =
    !returnsQuery.isPending &&
    !returnsQuery.isError &&
    pageData !== undefined &&
    (items.length > 0 || page > 1 || hasNextPage);

  return (
    <Card>
      <CardHeader
        title="Returns history"
        description="Posted sales returns and cash refund status across authorized branches."
      />
      <SalesReturnsFilterBar
        showBranchFilter={showBranchFilter}
        branches={branches}
        branchesLoading={branchesLoading}
        branchId={branchFilter}
        invoiceId={invoiceIdFilter}
        fromDate={fromDate}
        toDate={toDate}
        hasActiveFilters={hasActiveFilters}
        onBranchChange={setBranchFilter}
        onInvoiceIdChange={setInvoiceIdFilter}
        onFromDateChange={setFromDate}
        onToDateChange={setToDate}
        onClearFilters={handleClearFilters}
      />
      <SalesReturnsTable
        items={items}
        branchLabelsById={branchLabelsById}
        isPending={returnsQuery.isPending}
        showSkeleton={showSkeleton}
        isUpdating={isUpdating}
        errorMessage={
          returnsQuery.isError
            ? formatSalesReturnQueryError(
                returnsQuery.error,
                'Unable to load sales returns.'
              )
            : null
        }
        hasActiveFilters={hasActiveFilters}
        buildReturnDetailPath={buildReturnDetailPath}
        buildInvoiceDetailPath={buildInvoiceDetailPath}
        onRetry={() => void returnsQuery.refetch()}
        onClearFilters={handleClearFilters}
      />
      {showPagination ? (
        <Pagination
          className="border-border border-t px-4 py-3"
          page={page}
          pageSize={pageData.page_size || DEFAULT_PAGE_SIZE}
          itemCount={pageData.total_count}
          hasNextPage={hasNextPage}
          isDisabled={returnsQuery.isPlaceholderData}
          onPageChange={setPage}
        />
      ) : null}
    </Card>
  );
}
