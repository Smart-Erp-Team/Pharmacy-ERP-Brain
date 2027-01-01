import { useMemo, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { useAuth } from '../../../hooks/useAuth';
import {
  DEFAULT_DEBOUNCE_DELAY_MS,
  useDebouncedValue,
} from '../../../hooks/useDebouncedValue';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import { queryErrorFeedback } from '../../../lib/api/errorFormatting';
import {
  DEFAULT_PAGE_SIZE,
  hasNextNumberedPage,
  MAX_PAGE_SIZE,
} from '../../../lib/api/pagination';
import { extractBarcodeSearchTerm } from '../../../lib/barcode/gs1Parser';
import { getTodayLocalIsoDate } from '../../../lib/dateUtils';
import type {
  InventoryBatch,
  InventoryLocation,
  InventoryStockStatusFilter,
  StockBalance,
} from '../../../types/api';
import { useProductQuery, useProductsQuery } from '../../products';
import {
  INVENTORY_STOCK_STATUS_FILTERS,
  isInventoryStockStatusFilter,
} from '../api/inventoryApi';
import { formatUnitCost } from '../schemas/inventoryAdjustmentSchema';
import { useBranchStockOverview } from './useInventoryBranchSelector';
import {
  useAllInventoryLocationsQuery,
  useInventoryBalancesQuery,
} from './useInventoryQueries';

export interface GroupedBalanceItem {
  balance: StockBalance;
  location: InventoryLocation | undefined;
}

export const STOCK_BALANCES_PAGE_SIZE = DEFAULT_PAGE_SIZE;

const STOCK_STATUS_LABELS: Record<InventoryStockStatusFilter, string> = {
  IN_STOCK: 'In Stock',
  LOW_STOCK: 'Low Stock',
  OUT_OF_STOCK: 'Out of Stock',
  NEAR_EXPIRY: 'Expiring soon',
  EXPIRED: 'Expired',
};

export const BALANCE_STOCK_STATUS_OPTIONS = [
  { value: '', label: 'All statuses' },
  ...INVENTORY_STOCK_STATUS_FILTERS.map((status) => ({
    value: status,
    label: STOCK_STATUS_LABELS[status],
  })),
] as const;

export function isNonLotBatchNumber(
  batchNumber: string | null | undefined
): boolean {
  return (batchNumber ?? '').trim().toUpperCase() === 'NON-LOT';
}

export function localDateOffset(days = 0): string {
  const now = new Date();
  return getTodayLocalIsoDate(
    new Date(now.getFullYear(), now.getMonth(), now.getDate() + days)
  );
}

export function isBatchExpired(
  batch: Pick<InventoryBatch, 'batch_number' | 'expires_on' | 'quality_status'>,
  today = localDateOffset(0)
): boolean {
  if (batch.quality_status === 'EXPIRED') {
    return true;
  }
  return (
    !isNonLotBatchNumber(batch.batch_number) &&
    batch.expires_on !== null &&
    batch.expires_on <= today
  );
}

export function isBalanceExpired(
  balance: StockBalance,
  expiresOn: string | null,
  today = localDateOffset(0)
): boolean {
  return isBatchExpired({ ...balance, expires_on: expiresOn }, today);
}

export function sortBalancesFefo(
  items: readonly GroupedBalanceItem[]
): GroupedBalanceItem[] {
  return items.slice().sort((a, b) => {
    const expA = isNonLotBatchNumber(a.balance.batch_number)
      ? null
      : a.balance.expires_on;
    const expB = isNonLotBatchNumber(b.balance.batch_number)
      ? null
      : b.balance.expires_on;
    if (expA && expB) {
      const cmp = expA.localeCompare(expB);
      if (cmp !== 0) return cmp;
    } else if (expA) {
      return -1;
    } else if (expB) {
      return 1;
    }
    return a.balance.batch_id.localeCompare(b.balance.batch_id);
  });
}

export function summarizeAverageCost(
  items: readonly GroupedBalanceItem[]
): string {
  let weightedSum = 0;
  let totalQty = 0;
  let minCost: number | null = null;
  let maxCost: number | null = null;

  for (const { balance } of items) {
    const cost = balance.average_unit_cost;
    if (cost === null || !Number.isFinite(cost)) continue;
    minCost = minCost === null ? cost : Math.min(minCost, cost);
    maxCost = maxCost === null ? cost : Math.max(maxCost, cost);
    if (balance.on_hand_qty_base > 0) {
      weightedSum += cost * balance.on_hand_qty_base;
      totalQty += balance.on_hand_qty_base;
    }
  }

  if (minCost === null || maxCost === null) {
    return 'Unavailable';
  }
  if (totalQty > 0) {
    return formatUnitCost(weightedSum / totalQty);
  }
  const formattedMin = formatUnitCost(minCost);
  return minCost === maxCost
    ? formattedMin
    : `${formattedMin} – ${formatUnitCost(maxCost)}`;
}

/**
 * Hydrates `expiry_alert_days` from a single cached page of 200 products,
 * falling back to `GET /products/:id` only for IDs absent from that page.
 */
export function useBalanceProductDetails(
  items: readonly GroupedBalanceItem[],
  productId: string,
  branchId: string
) {
  const dated = items.some(
    ({ balance }) =>
      !isNonLotBatchNumber(balance.batch_number) && balance.expires_on !== null
  );
  const calendar = useBranchStockOverview(branchId, dated);
  const today = calendar.legacy
    ? localDateOffset()
    : calendar.data?.as_of_business_date;
  const needsRule =
    dated &&
    Boolean(today) &&
    items.some(
      ({ balance }) =>
        !isNonLotBatchNumber(balance.batch_number) &&
        balance.expires_on &&
        today !== undefined &&
        balance.expires_on > today &&
        balance.quality_status !== 'EXPIRED'
    );

  const cachedCatalogPage = useProductsQuery(
    { include_inactive: true, page: 1, page_size: MAX_PAGE_SIZE },
    { enabled: needsRule }
  );
  const cachedProduct = useMemo(
    () =>
      cachedCatalogPage.data?.items.find(
        (item) => item.product_id === productId
      ),
    [cachedCatalogPage.data?.items, productId]
  );
  const shouldFetchSingle =
    needsRule &&
    cachedCatalogPage.isFetched &&
    !cachedProduct &&
    !cachedCatalogPage.isError;
  const fallbackProduct = useProductQuery(productId, {
    enabled: shouldFetchSingle,
  });

  const resolvedProduct = cachedProduct ?? fallbackProduct.data;
  const hasRuleError =
    needsRule &&
    (cachedCatalogPage.isError ||
      (shouldFetchSingle && fallbackProduct.isError));
  const days =
    needsRule && !hasRuleError ? resolvedProduct?.expiry_alert_days : undefined;
  // StockBalanceRepository applies a 30-day default for a nonpositive rule.
  const cutoff =
    today && days !== undefined
      ? Date.parse(today) + (days > 0 ? days : 30) * 86400000
      : null;

  const rawError =
    dated && calendar.isError
      ? calendar.error
      : hasRuleError
        ? cachedCatalogPage.isError
          ? cachedCatalogPage.error
          : fallbackProduct.error
        : null;
  const errorFeedback = rawError
    ? queryErrorFeedback(rawError, {
        fallbackTitle:
          dated && calendar.isError
            ? 'Could not load business date'
            : 'Could not load expiry alert rule',
        fallbackMessage:
          dated && calendar.isError
            ? 'Could not load the pharmacy business date to highlight expired batches.'
            : 'Could not load the expiry alert threshold for this medicine.',
      })
    : null;

  return {
    today,
    cutoff,
    error:
      dated && calendar.isError
        ? 'Retry business date'
        : hasRuleError
          ? 'Retry expiry alert rule'
          : null,
    errorFeedback,
    retry: calendar.isError
      ? calendar.retry
      : cachedCatalogPage.isError
        ? () => void cachedCatalogPage.refetch()
        : () => void fallbackProduct.refetch(),
    loading:
      dated &&
      (calendar.isLoading ||
        (needsRule &&
          (cachedCatalogPage.isLoading ||
            (shouldFetchSingle && fallbackProduct.isLoading)))),
  };
}

export function useStockBalancesState(branchId: string) {
  const { can, canAccessBranch } = useAuth();
  const canReadBalances =
    Boolean(branchId.trim()) &&
    can('inventory:read') &&
    canAccessBranch(branchId);

  const [searchParams, setSearchParams] = useSearchParams();
  const urlSearch = searchParams.get('search') ?? '';
  const [searchState, setSearchState] = useState<{
    urlSearch: string;
    value: string;
  }>({ urlSearch, value: urlSearch });
  const search =
    searchState.urlSearch === urlSearch ? searchState.value : urlSearch;
  const setSearch = (value: string) => setSearchState({ urlSearch, value });
  const debouncedSearch = useDebouncedValue(search, DEFAULT_DEBOUNCE_DELAY_MS);
  const [location, setLocation] = useState({ branchId, id: '' });
  const locationId = location.branchId === branchId ? location.id : '';
  const setLocationId = (id: string) => setLocation({ branchId, id });
  const [paging, setPaging] = useState<{ scope: string; page: number }>({
    scope: '',
    page: 1,
  });
  const [expansion, setExpansion] = useState<{ scope: string; ids: string[] }>({
    scope: '',
    ids: [],
  });

  const rawStockStatus = searchParams.get('stock_status');
  const stockStatus: InventoryStockStatusFilter | '' =
    isInventoryStockStatusFilter(rawStockStatus) ? rawStockStatus : '';

  const effectiveSearch = extractBarcodeSearchTerm(debouncedSearch);
  const scopeKey = `${branchId}|${locationId}|${stockStatus}|${effectiveSearch}`;
  const page = paging.scope === scopeKey ? paging.page : 1;
  const expandScope = `${scopeKey}|${page}`;
  const expandedIds = expansion.scope === expandScope ? expansion.ids : [];

  const balancesQ = useInventoryBalancesQuery(
    {
      branch_id: branchId,
      location_id: locationId || undefined,
      search: effectiveSearch || undefined,
      stock_status: stockStatus || undefined,
      page,
      page_size: STOCK_BALANCES_PAGE_SIZE,
    },
    { enabled: canReadBalances }
  );
  const showInitialSkeleton = useDelayedLoading(balancesQ.isLoading);
  const isUpdating = useDelayedLoading(balancesQ.isPlaceholderData);
  const locationsQ = useAllInventoryLocationsQuery(
    {
      branch_id: branchId,
      include_inactive: true,
    },
    { enabled: canReadBalances }
  );

  const locationOptions = useMemo(() => {
    return [
      { value: '', label: 'All storage locations' },
      ...(locationsQ.data ?? []).map((loc) => ({
        value: loc.location_id,
        label: `${loc.name} (${loc.location_code})`,
      })),
    ];
  }, [locationsQ.data]);

  const setStockStatus = (nextValue: string) => {
    const nextStatus: InventoryStockStatusFilter | '' =
      isInventoryStockStatusFilter(nextValue) ? nextValue : '';
    const nextParams = new URLSearchParams(searchParams);
    if (nextStatus) {
      nextParams.set('stock_status', nextStatus);
    } else {
      nextParams.delete('stock_status');
    }
    setSearchParams(nextParams, { replace: true });
  };

  const pageItems = useMemo(
    () => balancesQ.data?.items ?? [],
    [balancesQ.data?.items]
  );

  const groupedProducts = useMemo(() => {
    const locMap = new Map(
      (locationsQ.data ?? []).map((l) => [l.location_id, l])
    );

    const groups = new Map<string, { items: GroupedBalanceItem[] }>();

    for (const balance of pageItems) {
      const loc = locMap.get(balance.location_id);
      const entry = groups.get(balance.product_id) ?? { items: [] };
      entry.items.push({ balance, location: loc });
      groups.set(balance.product_id, entry);
    }

    return Array.from(groups.entries()).sort(([, a], [, b]) => {
      const nameA = a.items[0]?.balance.product_name ?? '';
      const nameB = b.items[0]?.balance.product_name ?? '';
      return nameA.localeCompare(nameB);
    });
  }, [pageItems, locationsQ.data]);

  const totalCount = balancesQ.data?.total_count ?? null;
  const hasNextPage = hasNextNumberedPage(balancesQ.data);

  const handlePageChange = (nextPage: number) => {
    if (nextPage < 1) return;
    if (nextPage > page && !hasNextPage) return;
    setPaging({ scope: scopeKey, page: nextPage });
  };

  const toggleExpand = (productId: string) => {
    setExpansion((prev) => {
      const current = prev.scope === expandScope ? prev.ids : [];
      return {
        scope: expandScope,
        ids: current.includes(productId)
          ? current.filter((id) => id !== productId)
          : [...current, productId],
      };
    });
  };

  const clearFilters = () => {
    setSearch('');
    setLocationId('');
    if (searchParams.has('stock_status') || searchParams.has('search')) {
      const nextParams = new URLSearchParams(searchParams);
      nextParams.delete('stock_status');
      nextParams.delete('search');
      setSearchParams(nextParams, { replace: true });
    }
    setPaging({ scope: '', page: 1 });
  };

  const retry = () => {
    if (balancesQ.isError) void balancesQ.refetch();
    if (locationsQ.isError) void locationsQ.refetch();
  };

  const balancesErrorFeedback = balancesQ.isError
    ? queryErrorFeedback(balancesQ.error, {
        fallbackTitle: 'Could not load stock balances',
        fallbackMessage: 'Unable to retrieve balances for this branch.',
      })
    : null;
  const lookupErrorFeedback = locationsQ.isError
    ? queryErrorFeedback(locationsQ.error, {
        fallbackTitle: 'Some lookup details are unavailable',
        fallbackMessage: 'Location choices may be incomplete.',
      })
    : null;

  return {
    search,
    setSearch,
    stockStatus,
    setStockStatus,
    locationId,
    setLocationId,
    locationOptions,
    page,
    totalCount,
    hasNextPage,
    showPagination:
      groupedProducts.length > 0 ||
      page > 1 ||
      (totalCount !== null && totalCount > STOCK_BALANCES_PAGE_SIZE),
    paginationProps: {
      page,
      pageSize: STOCK_BALANCES_PAGE_SIZE,
      itemCount: totalCount,
      hasNextPage,
      isDisabled: balancesQ.isPlaceholderData,
      onPageChange: handlePageChange,
    },
    expandedIds,
    toggleExpand,
    groupedProducts,
    hasFilters:
      search.trim().length > 0 || locationId !== '' || stockStatus !== '',
    isLoading: balancesQ.isLoading,
    showInitialSkeleton,
    isUpdating,
    isRetrying: balancesQ.isFetching,
    isRetryingLookups: locationsQ.isFetching,
    isError: balancesQ.isError,
    errorFeedback: balancesErrorFeedback,
    errorMessage: balancesErrorFeedback?.message ?? null,
    supportRef: balancesErrorFeedback?.supportRef,
    lookupErrorFeedback,
    lookupErrorMessage: lookupErrorFeedback?.message ?? null,
    lookupSupportRef: lookupErrorFeedback?.supportRef,
    hasLookupError: locationsQ.isError,
    clearFilters,
    handlePageChange,
    retry,
  };
}
