import { useMemo, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { returnInvoiceFilterSchema } from '../schemas/salesReturnSchema';
import { useSalesHistoryPage } from './useSalesInvoicesFilters';
import {
  DEFAULT_PAGE,
  DEFAULT_PAGE_SIZE,
  MAX_PAGE_SIZE,
} from '../../../lib/api/pagination';
import type { SalesInvoicesSummaryQueryParams } from '../../../types/api';
import { useSalesBranches } from './useSalesBranches';
import {
  resolveSalesDatePresetRange,
  type SalesDatePresetId,
} from '../components/invoices/salesDatePresets';
import { buildBranchLabelsMap } from '../components/returns/returnDisplay';

export type ReturnRefundStatusFilter = 'ALL' | 'NOT_REFUNDED' | 'REFUNDED';

function parseRefundStatusParam(
  value: string | null
): ReturnRefundStatusFilter {
  const normalized = value?.trim();
  if (normalized === 'NOT_REFUNDED' || normalized === 'REFUNDED') {
    return normalized;
  }
  return 'ALL';
}

export function useSalesReturnsHistoryFilters() {
  const [searchParams] = useSearchParams();
  const {
    branches,
    all,
    showBranchFilter,
    initialBranch,
    resolveBranch,
    branchesLoading,
    directoryReady,
  } = useSalesBranches();
  const [branchSelection, setBranchSelection] = useState<{
    base: string;
    value: string;
  }>(() => ({
    base: initialBranch,
    value: initialBranch,
  }));
  const branchFilter =
    branchSelection.base === initialBranch
      ? branchSelection.value
      : initialBranch;
  const setBranchFilter = (value: string) =>
    setBranchSelection({ base: initialBranch, value });
  const [invoiceIdFilter, setInvoiceIdFilter] = useState('');
  const [refundStatusFilter, setRefundStatusFilter] =
    useState<ReturnRefundStatusFilter>(() =>
      parseRefundStatusParam(searchParams.get('refund_status'))
    );
  const [fromDate, setFromDate] = useState('');
  const [toDate, setToDate] = useState('');
  const [activeDatePreset, setActiveDatePreset] =
    useState<SalesDatePresetId>('ALL_TIME');

  const rawId = invoiceIdFilter.trim().toLowerCase();
  const invalidInvoiceId =
    rawId.length > 0 && !returnInvoiceFilterSchema.safeParse(rawId).success;
  const invoiceId = invalidInvoiceId ? undefined : rawId || undefined;
  const scopedBranchId = resolveBranch(branchFilter);
  const { page, setPage } = useSalesHistoryPage([
    scopedBranchId,
    invoiceId,
    refundStatusFilter,
    fromDate.trim(),
    toDate.trim(),
  ]);

  const branchLabelsById = useMemo(
    () => buildBranchLabelsMap(branches),
    [branches]
  );

  const hasActiveFilters = Boolean(
    activeDatePreset !== 'ALL_TIME' ||
    (showBranchFilter && scopedBranchId !== initialBranch) ||
    invoiceIdFilter.trim() ||
    refundStatusFilter !== 'ALL' ||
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
    setBranchFilter(initialBranch);
    setInvoiceIdFilter('');
    setRefundStatusFilter('ALL');
    setFromDate('');
    setToDate('');
    setActiveDatePreset('ALL_TIME');
    setPage(DEFAULT_PAGE);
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
    branchFilter: scopedBranchId,
    showBranchFilter,
    all,
    setBranchFilter,
    invoiceIdFilter,
    invalidInvoiceId,
    setInvoiceIdFilter,
    refundStatusFilter,
    setRefundStatusFilter,
    fromDate,
    setFromDate: handleFromDateChange,
    toDate,
    setToDate: handleToDateChange,
    activeDatePreset,
    applyDatePreset,
    page,
    setPage,
    branches,
    branchesLoading,
    directoryReady,
    branchLabelsById,
    hasActiveFilters,
    handleClearFilters,
    summaryParams,
    queryParams: {
      branch_id: scopedBranchId || undefined,
      invoice_id: invoiceId,
      from_date: fromDate.trim() || undefined,
      to_date: toDate.trim() || undefined,
      page: refundStatusFilter !== 'ALL' ? DEFAULT_PAGE : page,
      page_size:
        refundStatusFilter !== 'ALL' ? MAX_PAGE_SIZE : DEFAULT_PAGE_SIZE,
    },
  };
}
