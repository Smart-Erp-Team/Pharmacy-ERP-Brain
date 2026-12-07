import { useMemo, useState } from 'react';
import { useDebouncedValue } from '../../../hooks/useDebouncedValue';
import { DEFAULT_PAGE } from '../../../lib/api/pagination';
import { useAllBranchesQuery } from '../../branches';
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

export function useSalesInvoicesFilters(
  canRead: boolean,
  showBranchFilter: boolean,
  activeBranchId: string | null
) {
  const [lastBranchId, setLastBranchId] = useState(activeBranchId);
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
  ) => setFilters((prev) => ({ ...prev, [key]: value }));

  const handleClearFilters = () => {
    setFilters(EMPTY_INVOICE_FILTERS);
    setPageState({ scope, page: DEFAULT_PAGE });
  };

  return {
    filters,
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
    updateFilter,
    handleClearFilters,
  };
}
