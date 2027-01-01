import { useMemo, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import {
  DEFAULT_DEBOUNCE_DELAY_MS,
  useDebouncedValue,
} from '../../../hooks/useDebouncedValue';
import type { SalesReturnSummary } from '../../../types/api';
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

const INVOICE_UUID_PATTERN =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const NIL_UUID = '00000000-0000-0000-0000-000000000000';

/**
 * `GET /api/v1/sales-returns` validates `invoice_id` strictly as a UUID (`422`
 * on partial text), so only a complete, non-nil invoice UUID is sent to the server.
 */
export function toInvoiceUuidFilter(term: string): string | undefined {
  const normalized = term.trim().toLowerCase();
  return INVOICE_UUID_PATTERN.test(normalized) && normalized !== NIL_UUID
    ? normalized
    : undefined;
}

/**
 * Case-insensitive prefix/substring match across the return's human-facing
 * identifiers for non-UUID searches (filtered client-side).
 */
export function filterReturnsBySearch(
  items: readonly SalesReturnSummary[],
  term: string
): SalesReturnSummary[] {
  const needle = term.trim().toLowerCase();
  if (!needle) return [...items];
  return items.filter((item) =>
    [item.return_no, item.invoice_no, item.invoice_id, item.reason_code].some(
      (value) =>
        typeof value === 'string' && value.toLowerCase().includes(needle)
    )
  );
}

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
  const [searchTerm, setSearchTerm] = useState('');
  const [refundStatusFilter, setRefundStatusFilter] =
    useState<ReturnRefundStatusFilter>(() =>
      parseRefundStatusParam(searchParams.get('refund_status'))
    );
  const [fromDate, setFromDate] = useState('');
  const [toDate, setToDate] = useState('');
  const [activeDatePreset, setActiveDatePreset] =
    useState<SalesDatePresetId>('ALL_TIME');

  const debouncedSearch = useDebouncedValue(
    searchTerm.trim(),
    DEFAULT_DEBOUNCE_DELAY_MS
  );
  const invoiceId = toInvoiceUuidFilter(debouncedSearch);
  const clientSearch = invoiceId ? '' : debouncedSearch;
  const isSearchPending = searchTerm.trim() !== debouncedSearch;
  const loadsFullWindow = refundStatusFilter !== 'ALL' || clientSearch !== '';
  const scopedBranchId = resolveBranch(branchFilter);
  const { page, setPage } = useSalesHistoryPage([
    scopedBranchId,
    invoiceId,
    clientSearch,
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
    searchTerm.trim() ||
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
    setSearchTerm('');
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
    searchTerm,
    setSearchTerm,
    clientSearch,
    isSearchPending,
    loadsFullWindow,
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
      page: loadsFullWindow ? DEFAULT_PAGE : page,
      page_size: loadsFullWindow ? MAX_PAGE_SIZE : DEFAULT_PAGE_SIZE,
    },
  };
}
