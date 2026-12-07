import { useMemo, useState } from 'react';
import { Card, CardHeader } from '../../../../components/ui/Card';
import { Pagination } from '../../../../components/ui/Pagination';
import { useDelayedLoading } from '../../../../hooks/useDelayedLoading';
import {
  DEFAULT_PAGE_SIZE,
  hasNextNumberedPage,
} from '../../../../lib/api/pagination';
import { useAllBranchesQuery } from '../../../branches';
import { useSalesReturnsQuery } from '../../hooks/useSalesReturns';
import { formatSalesReturnQueryError } from '../../schemas/salesReturnErrorMapper';
import { buildBranchLabelsMap } from './returnDisplay';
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
  const [branchFilter, setBranchFilter] = useState('');
  const [invoiceIdFilter, setInvoiceIdFilter] = useState('');
  const [fromDate, setFromDate] = useState('');
  const [toDate, setToDate] = useState('');

  const scopedBranchId = showBranchFilter
    ? branchFilter.trim()
    : effectiveBranchId.trim();
  const filterScopeKey = JSON.stringify([
    scopedBranchId,
    invoiceIdFilter.trim(),
    fromDate.trim(),
    toDate.trim(),
  ]);
  const [paginationState, setPaginationState] = useState({
    scopeKey: filterScopeKey,
    page: 1,
  });
  const page =
    paginationState.scopeKey === filterScopeKey ? paginationState.page : 1;

  const branchesQuery = useAllBranchesQuery({}, { enabled: showBranchFilter });
  const branches = useMemo(
    () => branchesQuery.data ?? [],
    [branchesQuery.data]
  );
  const branchLabelsById = useMemo(
    () => buildBranchLabelsMap(branches),
    [branches]
  );

  const returnsQuery = useSalesReturnsQuery({
    branch_id: scopedBranchId || undefined,
    invoice_id: invoiceIdFilter.trim() || undefined,
    from_date: fromDate.trim() || undefined,
    to_date: toDate.trim() || undefined,
    page,
    page_size: DEFAULT_PAGE_SIZE,
  });
  const isUpdating = useDelayedLoading(returnsQuery.isPlaceholderData);

  const items = returnsQuery.data?.items ?? [];
  const pageData = returnsQuery.data;
  const hasNextPage = hasNextNumberedPage(pageData);
  const showPagination =
    !returnsQuery.isPending &&
    !returnsQuery.isError &&
    pageData !== undefined &&
    (items.length > 0 || page > 1 || hasNextPage);
  const hasActiveFilters = Boolean(
    (showBranchFilter && branchFilter.trim()) ||
    invoiceIdFilter.trim() ||
    fromDate.trim() ||
    toDate.trim()
  );

  const handleClearFilters = () => {
    setBranchFilter('');
    setInvoiceIdFilter('');
    setFromDate('');
    setToDate('');
    setPaginationState({ scopeKey: filterScopeKey, page: 1 });
  };

  return (
    <Card>
      <CardHeader
        title="Returns history"
        description="Posted sales returns and cash refund status across authorized branches."
      />
      <SalesReturnsFilterBar
        showBranchFilter={showBranchFilter}
        branches={branches}
        branchesLoading={branchesQuery.isPending}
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
          onPageChange={(nextPage) =>
            setPaginationState({ scopeKey: filterScopeKey, page: nextPage })
          }
        />
      ) : null}
    </Card>
  );
}
