import { useMemo, useState } from 'react';
import { useDebouncedValue } from '../../../hooks/useDebouncedValue';
import { DEFAULT_PAGE } from '../../../lib/api/pagination';
import { useAllBranchesQuery } from '../../branches';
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

export function useSalesInvoicesFilters(
  canRead: boolean,
  showBranchFilter: boolean,
  activeBranchId: string | null
) {
  const [lastBranchId, setLastBranchId] = useState(activeBranchId);
  const [activeDatePreset, setActiveDatePreset] =
    useState<SalesDatePresetId>('ALL_TIME');
  const [filters, setFilters] = useState<InvoiceFilterState>(() => ({
    ...EMPTY_INVOICE_FILTERS,
    branchId: showBranchFilter ? (activeBranchId ?? '') : '',
  }));

  if (activeBranchId !== lastBranchId) {
    setLastBranchId(activeBranchId);
    if (showBranchFilter) {
      setFilters((prev) => ({ ...prev, branchId: activeBranchId ?? '' }));
    }
  }

  const debouncedInvoiceNo = useDebouncedValue(filters.invoiceNo.trim());
  const effectiveBranchId = showBranchFilter
    ? filters.branchId || undefined
    : activeBranchId || undefined;
  const queryFilters = { ...filters, invoiceNo: debouncedInvoiceNo };
  const scope = `${activeBranchId ?? ''}\u0000${effectiveBranchId ?? ''}\u0000${debouncedInvoiceNo}\u0000${filters.paymentStatus}\u0000${filters.fromDate}\u0000${filters.toDate}`;
  const [pageState, setPageState] = useState({ scope, page: DEFAULT_PAGE });
  if (pageState.scope !== scope) {
    setPageState({ scope, page: DEFAULT_PAGE });
  }
  const page = pageState.scope === scope ? pageState.page : DEFAULT_PAGE;

  const branchesQuery = useAllBranchesQuery(
    { include_inactive: false },
    { enabled: canRead && showBranchFilter }
  );
  const branchNameById = useMemo(
    () => buildBranchLabelMap(branchesQuery.data ?? []),
    [branchesQuery.data]
  );
  const branchOptions = useMemo(
    () => buildBranchOptions(branchesQuery.data ?? [], branchNameById),
    [branchesQuery.data, branchNameById]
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
    setFilters(EMPTY_INVOICE_FILTERS);
    setActiveDatePreset('ALL_TIME');
    setPageState({ scope, page: DEFAULT_PAGE });
  };

  const summaryParams: SalesInvoicesSummaryQueryParams = {
    ...(effectiveBranchId ? { branch_id: effectiveBranchId } : {}),
    ...(debouncedInvoiceNo ? { invoice_no: debouncedInvoiceNo } : {}),
    ...(filters.paymentStatus ? { payment_status: filters.paymentStatus } : {}),
    ...(filters.fromDate ? { from_date: filters.fromDate } : {}),
    ...(filters.toDate ? { to_date: filters.toDate } : {}),
  };

  return {
    filters,
    activeDatePreset,
    applyDatePreset,
    page,
    setPage: (nextPage: number) => setPageState({ scope, page: nextPage }),
    branchNameById,
    branchOptions,
    hasActiveFilters: hasActiveInvoiceFilters(filters, showBranchFilter),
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
