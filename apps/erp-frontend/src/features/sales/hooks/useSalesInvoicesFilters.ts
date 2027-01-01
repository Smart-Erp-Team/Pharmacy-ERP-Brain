import { useReturnWindowStart } from './useSalesBusinessDate';
import { useSalesInvoicesQuery } from './useSalesInvoices';
import { useMemo, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import {
  DEFAULT_DEBOUNCE_DELAY_MS,
  useDebouncedValue,
} from '../../../hooks/useDebouncedValue';
import { DEFAULT_PAGE, DEFAULT_PAGE_SIZE } from '../../../lib/api/pagination';
import { useSalesBranches } from './useSalesBranches';
import type { SalesInvoicesSummaryQueryParams } from '../../../types/api';
import {
  EMPTY_INVOICE_FILTERS,
  buildInvoicesQueryParams,
  hasActiveInvoiceFilters,
  type InvoiceFilterState,
} from '../components/invoices/invoiceFilters';
import {
  buildBranchLabelMap,
  buildBranchOptions,
} from '../components/invoices/invoiceFormatters';
import {
  resolveSalesDatePresetRange,
  type SalesDatePresetId,
} from '../components/invoices/salesDatePresets';

// Store the latest filter scope, so A → B → A cannot revive A's old page.
export function useSalesHistoryPage(filters: readonly unknown[]) {
  const scope = JSON.stringify(filters);
  const [state, setState] = useState({ scope, page: DEFAULT_PAGE });
  if (state.scope !== scope) setState({ scope, page: DEFAULT_PAGE });
  return {
    page: state.scope === scope ? state.page : DEFAULT_PAGE,
    setPage: (page: number) => setState({ scope, page }),
  };
}

const ISO_DATE_PATTERN = /^\d{4}-\d{2}-\d{2}$/;

function parseInitialDateParam(value: string | null): string {
  const trimmed = value?.trim() ?? '';
  return ISO_DATE_PATTERN.test(trimmed) ? trimmed : '';
}

function parseInitialPresetParam(
  value: string | null,
  fromDate: string,
  toDate: string
): SalesDatePresetId {
  switch (value?.trim()) {
    case 'TODAY':
    case 'THIS_WEEK':
    case 'THIS_MONTH':
    case 'ALL_TIME':
    case 'CUSTOM':
      return value.trim() as SalesDatePresetId;
    default:
      return fromDate || toDate ? 'CUSTOM' : 'ALL_TIME';
  }
}

export function useSalesInvoicesFilters() {
  const [searchParams] = useSearchParams();
  const initialFromDate = parseInitialDateParam(searchParams.get('from_date'));
  const initialToDate = parseInitialDateParam(searchParams.get('to_date'));
  const initialPreset = parseInitialPresetParam(
    searchParams.get('preset'),
    initialFromDate,
    initialToDate
  );
  const {
    showBranchFilter,
    directoryReady,
    access,
    initialBranch: activeBranchId,
    all,
    branches,
    resolveBranch,
  } = useSalesBranches();
  const [lastBranchId, setLastBranchId] = useState(activeBranchId);
  const [activeDatePreset, setActiveDatePreset] =
    useState<SalesDatePresetId>(initialPreset);
  const [filters, setFilters] = useState<InvoiceFilterState>(() => ({
    ...EMPTY_INVOICE_FILTERS,
    branchId: showBranchFilter ? activeBranchId : '',
    fromDate: initialFromDate,
    toDate: initialToDate,
  }));

  if (activeBranchId !== lastBranchId) {
    setLastBranchId(activeBranchId);
    if (showBranchFilter) {
      setFilters((prev) => ({ ...prev, branchId: activeBranchId }));
    }
  }

  const debouncedInvoiceNo = useDebouncedValue(
    filters.invoiceNo.trim(),
    DEFAULT_DEBOUNCE_DELAY_MS
  );
  const effectiveBranchId = resolveBranch(filters.branchId) || undefined;
  const queryFilters = { ...filters, invoiceNo: debouncedInvoiceNo };
  const { page, setPage } = useSalesHistoryPage([
    activeBranchId,
    effectiveBranchId,
    debouncedInvoiceNo,
    filters.paymentStatus,
    filters.fromDate,
    filters.toDate,
  ]);

  const branchNameById = useMemo(
    () => buildBranchLabelMap(branches),
    [branches]
  );
  const branchOptions = useMemo(
    () =>
      buildBranchOptions(branches, branchNameById).filter(
        (option) => all || typeof option === 'string' || option.value
      ),
    [branches, branchNameById, all]
  );

  const updateFilter = <K extends keyof InvoiceFilterState>(
    key: K,
    value: InvoiceFilterState[K]
  ) => {
    if (key === 'fromDate' || key === 'toDate') {
      setActiveDatePreset('CUSTOM');
    }
    setFilters((prev) => ({ ...prev, [key]: value }));
  };

  const applyDatePreset = (preset: SalesDatePresetId) => {
    setActiveDatePreset(preset);
    if (preset === 'CUSTOM') {
      return;
    }
    const range = resolveSalesDatePresetRange(preset);
    setFilters((prev) => ({
      ...prev,
      fromDate: range.fromDate,
      toDate: range.toDate,
    }));
  };

  const handleClearFilters = () => {
    setFilters({ ...EMPTY_INVOICE_FILTERS, branchId: activeBranchId });
    setActiveDatePreset('ALL_TIME');
    setPage(DEFAULT_PAGE);
  };

  const summaryParams: SalesInvoicesSummaryQueryParams = {
    ...(effectiveBranchId ? { branch_id: effectiveBranchId } : {}),
    ...(debouncedInvoiceNo ? { invoice_no: debouncedInvoiceNo } : {}),
    ...(filters.paymentStatus ? { payment_status: filters.paymentStatus } : {}),
    ...(filters.fromDate ? { from_date: filters.fromDate } : {}),
    ...(filters.toDate ? { to_date: filters.toDate } : {}),
  };

  return {
    access,
    directoryReady,
    filters: { ...filters, branchId: effectiveBranchId ?? '' },
    showBranchFilter,
    activeDatePreset,
    applyDatePreset,
    page,
    setPage,
    branchNameById,
    branchOptions,
    hasActiveFilters:
      activeDatePreset !== 'ALL_TIME' ||
      hasActiveInvoiceFilters(
        filters,
        showBranchFilter && (effectiveBranchId ?? '') !== activeBranchId
      ),
    queryParams: buildInvoicesQueryParams(
      page,
      queryFilters,
      effectiveBranchId
    ),
    summaryParams,
    updateFilter,
    handleClearFilters,
  };
}
export function useReturnInvoicePicker(branchId: string) {
  const [search, setSearch] = useState('');
  const [recent, setRecent] = useState(true);
  const invoiceNo = useDebouncedValue(search.trim(), DEFAULT_DEBOUNCE_DELAY_MS);
  const fromDate = useReturnWindowStart(branchId);
  const { page, setPage } = useSalesHistoryPage([
    branchId,
    invoiceNo,
    recent ? fromDate : null,
  ]);
  const invoicesQuery = useSalesInvoicesQuery(
    {
      branch_id: branchId,
      invoice_no: invoiceNo || undefined,
      from_date: recent ? fromDate : undefined,
      page,
      page_size: DEFAULT_PAGE_SIZE,
    },
    { enabled: Boolean(branchId) }
  );
  return {
    search,
    setSearch,
    recent,
    setRecent,
    fromDate,
    page,
    setPage,
    invoicesQuery,
    busy: invoicesQuery.isPlaceholderData || search.trim() !== invoiceNo,
  };
}
