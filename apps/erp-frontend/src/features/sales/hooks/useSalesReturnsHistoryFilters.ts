import { useMemo, useState } from 'react';
import { DEFAULT_PAGE_SIZE } from '../../../lib/api/pagination';
import { useAllBranchesQuery } from '../../branches';
import { buildBranchLabelsMap } from '../components/returns/returnDisplay';

export function useSalesReturnsHistoryFilters(
  showBranchFilter: boolean,
  effectiveBranchId: string
) {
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

  return {
    branchFilter,
    setBranchFilter,
    invoiceIdFilter,
    setInvoiceIdFilter,
    fromDate,
    setFromDate,
    toDate,
    setToDate,
    page,
    setPage: (nextPage: number) =>
      setPaginationState({ scopeKey: filterScopeKey, page: nextPage }),
    branches,
    branchesLoading: branchesQuery.isPending,
    branchLabelsById,
    hasActiveFilters,
    handleClearFilters,
    queryParams: {
      branch_id: scopedBranchId || undefined,
      invoice_id: invoiceIdFilter.trim() || undefined,
      from_date: fromDate.trim() || undefined,
      to_date: toDate.trim() || undefined,
      page,
      page_size: DEFAULT_PAGE_SIZE,
    },
  };
}
