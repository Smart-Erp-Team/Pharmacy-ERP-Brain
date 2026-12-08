import { useMemo, useState } from 'react';
import { DEFAULT_PAGE_SIZE } from '../../../lib/api/pagination';
import type { SalesInvoicesSummaryQueryParams } from '../../../types/api';
import { useAllBranchesQuery } from '../../branches';
import {
  resolveSalesDatePresetRange,
  type SalesDatePresetId,
} from '../components/invoices/salesDatePresets';
import { buildBranchLabelsMap } from '../components/returns/returnDisplay';

export function useSalesReturnsHistoryFilters(
  showBranchFilter: boolean,
  effectiveBranchId: string
) {
  const [branchFilter, setBranchFilter] = useState('');
  const [invoiceIdFilter, setInvoiceIdFilter] = useState('');
  const [fromDate, setFromDate] = useState('');
  const [toDate, setToDate] = useState('');
  const [activeDatePreset, setActiveDatePreset] =
    useState<SalesDatePresetId>('ALL_TIME');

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

  const handleFromDateChange = (value: string) => {
    setFromDate(value);
    setActiveDatePreset('CUSTOM');
  };

  const handleToDateChange = (value: string) => {
    setToDate(value);
    setActiveDatePreset('CUSTOM');
  };

  const applyDatePreset = (preset: SalesDatePresetId) => {
    setActiveDatePreset(preset);
    if (preset === 'CUSTOM') {
      return;
    }
    const range = resolveSalesDatePresetRange(preset);
    setFromDate(range.fromDate);
    setToDate(range.toDate);
  };

  const handleClearFilters = () => {
    setBranchFilter('');
    setInvoiceIdFilter('');
    setFromDate('');
    setToDate('');
    setActiveDatePreset('ALL_TIME');
    setPaginationState({ scopeKey: filterScopeKey, page: 1 });
  };

  const summaryParams: Pick<
    SalesInvoicesSummaryQueryParams,
    'branch_id' | 'from_date' | 'to_date'
  > = {
    ...(scopedBranchId ? { branch_id: scopedBranchId } : {}),
    ...(fromDate.trim() ? { from_date: fromDate.trim() } : {}),
    ...(toDate.trim() ? { to_date: toDate.trim() } : {}),
  };

  return {
    branchFilter,
    setBranchFilter,
    invoiceIdFilter,
    setInvoiceIdFilter,
    fromDate,
    setFromDate: handleFromDateChange,
    toDate,
    setToDate: handleToDateChange,
    activeDatePreset,
    applyDatePreset,
    page,
    setPage: (nextPage: number) =>
      setPaginationState({ scopeKey: filterScopeKey, page: nextPage }),
    branches,
    branchesLoading: branchesQuery.isPending,
    branchLabelsById,
    hasActiveFilters,
    handleClearFilters,
    summaryParams,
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
