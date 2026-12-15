import {
  type ErrorFeedback,
  errorFeedback,
  formatApiErrorMessage,
  getServerSupportTraceId,
} from '../../../lib/api/errorFormatting';
import { getTodayLocalIsoDate } from '../../../lib/dateUtils';
import { useProductQuery } from '../../products';
import { formatNumericDisplay } from '../schemas/inventoryAdjustmentSchema';
import { useMemo, useRef, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { zodResolver } from '@hookform/resolvers/zod';
import { useForm, useWatch } from 'react-hook-form';
import { toast } from '../../../lib/toast';
import type { BadgeVariant } from '../../../components/ui/Badge';
import { useAuth } from '../../../hooks/useAuth';
import {
  DEFAULT_DEBOUNCE_DELAY_MS,
  useDebouncedValue,
} from '../../../hooks/useDebouncedValue';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import {
  hasNextNumberedPage,
  DEFAULT_PAGE_SIZE,
} from '../../../lib/api/pagination';
import type {
  BatchQualityStatus,
  InventoryBatch,
  InventoryLocation,
  InventoryStockStatusFilter,
  LocationType,
  RuntimeMode,
  StockBalance,
} from '../../../types/api';
import { useAllBranchesQuery, type Branch } from '../../branches';
import { useDashboardOverviewQuery } from '../../../lib/dashboardCache';
import { useCapabilitiesQuery } from '../../../lib/auth/capabilities';
import {
  INVENTORY_STOCK_STATUS_FILTERS,
  isInventoryStockStatusFilter,
} from '../api/inventoryApi';
import {
  applyCreateLocationFormApiError,
  applyEditLocationFormApiError,
} from '../schemas/inventoryErrorMapper';
import {
  createEditLocationFormSchema,
  createLocationFormSchema,
  DEFAULT_LOCATION_FORM_VALUES,
  locationDtoToFormValues,
  toCreateLocationPayload,
  toLocationPatchPayload,
  type CreateLocationFormValues,
  type EditLocationFormValues,
} from '../schemas/inventoryLocationSchema';
import {
  useCreateInventoryLocationMutation,
  usePatchInventoryLocationMutation,
} from './useInventoryMutations';
import {
  useAllInventoryLocationsQuery,
  useInventoryBalancesQuery,
  useInventoryLocationsQuery,
} from './useInventoryQueries';

export interface InventoryBranchOption {
  value: string;
  label: string;
}

export interface UseInventoryBranchStateResult {
  branches: readonly Branch[];
  branchOptions: readonly InventoryBranchOption[];
  branchId: string;
  branchName: string;
  isBranchesLoading: boolean;
  branchesError: string | null;
  branchesSupportRef?: string;
  onSelectBranch: (nextBranchId: string) => void;
  onRetryBranches: () => void;
  canReadBalances: boolean;
  canReadLedger: boolean;
  canWriteLocations: boolean;
  canWriteAdjustments: boolean;
  isAdmin: boolean;
  runtime: RuntimeMode | null;
}

export type SellableFilter = 'ALL' | 'SELLABLE' | 'NON_SELLABLE';

export interface GroupedBalanceItem {
  balance: StockBalance;
  location: InventoryLocation | undefined;
}

export const STOCK_BALANCES_PAGE_SIZE = DEFAULT_PAGE_SIZE;
export const STORAGE_LOCATIONS_PAGE_SIZE = 20;

const STOCK_STATUS_LABELS: Record<InventoryStockStatusFilter, string> = {
  IN_STOCK: 'In Stock',
  LOW_STOCK: 'Low Stock',
  OUT_OF_STOCK: 'Out of Stock',
  NEAR_EXPIRY: 'Near Expiry',
  EXPIRED: 'Expired',
};

export const BALANCE_STOCK_STATUS_OPTIONS = [
  { value: '', label: 'All statuses' },
  ...INVENTORY_STOCK_STATUS_FILTERS.map((status) => ({
    value: status,
    label: STOCK_STATUS_LABELS[status],
  })),
] as const;

export const LOCATION_SELLABLE_OPTIONS = [
  { value: 'ALL', label: 'All' },
  { value: 'SELLABLE', label: 'Sellable only' },
  { value: 'NON_SELLABLE', label: 'Non-sellable only' },
] as const;

export const LOCATION_TYPE_BADGE_VARIANT: Record<LocationType, BadgeVariant> = {
  SELLABLE: 'success',
  QUARANTINE: 'warning',
  DAMAGED: 'danger',
  SCRAP: 'danger',
};

export const BATCH_QUALITY_BADGE_VARIANT: Record<
  BatchQualityStatus,
  BadgeVariant
> = {
  AVAILABLE: 'success',
  QUARANTINED: 'warning',
  EXPIRED: 'danger',
  RECALLED: 'danger',
};

export function parseSellableFilter(value: string): SellableFilter {
  if (value === 'SELLABLE' || value === 'NON_SELLABLE') return value;
  return 'ALL';
}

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

export function useInventoryBranchState(): UseInventoryBranchStateResult {
  const {
    activeBranchId,
    branchScope,
    branchIds,
    runtime,
    hasRole,
    hasAnyRole,
    can,
    canAccessBranch,
    setActiveBranch,
  } = useAuth();

  const isAdmin = hasRole('Admin');

  const branchesQuery = useAllBranchesQuery({ include_inactive: false });

  const branches = useMemo<readonly Branch[]>(() => {
    return (branchesQuery.data ?? []).filter(
      (branch) => branch.is_active && canAccessBranch(branch.branch_id)
    );
  }, [branchesQuery.data, canAccessBranch]);

  const branchOptions = useMemo<readonly InventoryBranchOption[]>(() => {
    if (branches.length > 0) {
      return branches.map((branch) => ({
        value: branch.branch_id,
        label: `${branch.name} (${branch.branch_code})`,
      }));
    }

    const candidateIds: string[] = [];
    if (branchScope === 'ASSIGNED' || !isAdmin) {
      for (const id of branchIds) {
        const trimmed = id.trim();
        if (
          trimmed &&
          canAccessBranch(trimmed) &&
          !candidateIds.includes(trimmed)
        ) {
          candidateIds.push(trimmed);
        }
      }
    }

    if (
      activeBranchId &&
      canAccessBranch(activeBranchId) &&
      !candidateIds.includes(activeBranchId)
    ) {
      candidateIds.unshift(activeBranchId);
    }

    return candidateIds.map((id) => ({
      value: id,
      label: `Branch ${id.slice(0, 8)}`,
    }));
  }, [
    branches,
    branchScope,
    isAdmin,
    branchIds,
    activeBranchId,
    canAccessBranch,
  ]);

  const branchId = useMemo(() => {
    const allowedSet = new Set(branchOptions.map((option) => option.value));
    if (activeBranchId && allowedSet.has(activeBranchId)) {
      return activeBranchId;
    }
    return branchOptions[0]?.value ?? '';
  }, [branchOptions, activeBranchId]);

  const branchName = useMemo(() => {
    if (!branchId) return 'Unavailable';
    const matchedBranch = branches.find((item) => item.branch_id === branchId);
    if (matchedBranch) {
      return `${matchedBranch.name} (${matchedBranch.branch_code})`;
    }
    const matchedOption = branchOptions.find((item) => item.value === branchId);
    return matchedOption?.label ?? `Branch ${branchId.slice(0, 8)}`;
  }, [branchId, branches, branchOptions]);

  const onSelectBranch = (nextBranchId: string) => {
    const trimmed = nextBranchId.trim();
    if (!trimmed || !canAccessBranch(trimmed)) return;
    setActiveBranch(trimmed);
  };

  const onRetryBranches = () => {
    void branchesQuery.refetch();
  };

  const branchesError = branchesQuery.isError
    ? formatApiErrorMessage(branchesQuery.error, 'Unable to load branches.')
    : null;

  return {
    branches,
    branchOptions,
    branchId,
    branchName,
    isBranchesLoading: branchesQuery.isLoading,
    branchesError,
    branchesSupportRef: getServerSupportTraceId(branchesQuery.error),
    onSelectBranch,
    onRetryBranches,
    canReadBalances: can('inventory:read'),
    canReadLedger: hasAnyRole(['Admin', 'Pharmacist']) && can('inventory:read'),
    canWriteLocations:
      hasAnyRole(['Admin', 'Pharmacist']) &&
      can('inventory:write') &&
      runtime === 'Cloud',
    canWriteAdjustments:
      hasAnyRole(['Admin', 'Pharmacist']) &&
      can('inventory:write') &&
      runtime === 'BranchLocal',
    isAdmin,
    runtime,
  };
}

// Inventory is available on Stage 1. The dashboard and stock-status filters require Stage 2.
function useBranchStockOverview(branchId: string, enabled = true) {
  const active = enabled && Boolean(branchId.trim());
  const capabilities = useCapabilitiesQuery({ enabled: active });
  const supported = (capabilities.data?.stage ?? 0) >= 2;
  const overview = useDashboardOverviewQuery(branchId, {
    enabled: active && supported,
  });
  const legacy = capabilities.data?.stage === 1;
  const error = capabilities.isError || (supported && overview.isError);
  return {
    supported,
    legacy,
    data: supported && !error ? overview.data : undefined,
    isLoading: capabilities.isLoading || (supported && overview.isLoading),
    isError: error,
    retry: () => {
      if (capabilities.isError) void capabilities.refetch();
      else if (supported && overview.isError) void overview.refetch();
    },
  };
}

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
    !!today &&
    items.some(
      ({ balance }) =>
        !isNonLotBatchNumber(balance.batch_number) &&
        balance.expires_on &&
        balance.expires_on > today &&
        balance.quality_status !== 'EXPIRED'
    );
  const product = useProductQuery(productId, { enabled: needsRule });
  const days =
    needsRule && !product.isError ? product.data?.expiry_alert_days : undefined;
  // StockBalanceRepository applies a 30-day default for a nonpositive rule.
  const cutoff =
    today && days !== undefined
      ? Date.parse(today) + (days > 0 ? days : 30) * 86400000
      : null;

  return {
    today,
    cutoff,
    error:
      dated && calendar.isError
        ? 'Retry business date'
        : needsRule && product.isError
          ? 'Retry expiry alert rule'
          : null,
    retry: calendar.isError ? calendar.retry : () => void product.refetch(),
    loading: dated && (calendar.isLoading || (needsRule && product.isLoading)),
  };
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
    return formatNumericDisplay(weightedSum / totalQty, { maxDecimals: 4 });
  }
  const formattedMin = formatNumericDisplay(minCost);
  return minCost === maxCost
    ? formattedMin
    : `${formattedMin} – ${formatNumericDisplay(maxCost)}`;
}

const ALERT_PAGE_SIZE = 5;

export function useStockOverviewData(branchId: string) {
  const [page, setPage] = useState(1);
  const dashboard = useBranchStockOverview(branchId);
  const balances = useInventoryBalancesQuery({
    branch_id: branchId,
    page,
    page_size: STOCK_BALANCES_PAGE_SIZE,
  });
  const locations = useAllInventoryLocationsQuery({
    branch_id: branchId,
    include_inactive: true,
  });
  const preview = { branch_id: branchId, page: 1, page_size: ALERT_PAGE_SIZE };
  const expired = useInventoryBalancesQuery(
    { ...preview, stock_status: 'EXPIRED' },
    { enabled: dashboard.supported }
  );
  const near = useInventoryBalancesQuery(
    { ...preview, stock_status: 'NEAR_EXPIRY' },
    { enabled: dashboard.supported }
  );

  const pageRows =
    balances.isError || balances.isPlaceholderData
      ? undefined
      : balances.data?.items;
  const rows = pageRows ?? [];
  const businessDate = dashboard.data?.as_of_business_date;
  const flaggedRows = new Map<
    string,
    { balance: StockBalance; reason: string }
  >();
  const addFlag = (balance: StockBalance, reason: string) => {
    if (balance.branch_id !== branchId) return;
    const key = balance.location_id + '|' + balance.batch_id;
    const held =
      balance.quality_status === 'QUARANTINED' ||
      balance.quality_status === 'RECALLED';
    flaggedRows.set(key, {
      balance,
      reason:
        held && balance.quality_status !== reason
          ? reason + ' · ' + balance.quality_status
          : reason,
    });
  };
  for (const row of rows) {
    if (
      row.quality_status === 'QUARANTINED' ||
      row.quality_status === 'RECALLED'
    )
      addFlag(row, row.quality_status);
    if (
      row.quality_status === 'EXPIRED' ||
      (dashboard.legacy && isBatchExpired(row))
    )
      addFlag(row, 'Expired');
  }
  if (dashboard.supported) {
    for (const row of near.data?.items ?? []) addFlag(row, 'Expiring soon');
    for (const row of expired.data?.items ?? []) addFlag(row, 'Expired');
  }
  const queries = [
    balances,
    locations,
    ...(dashboard.supported ? [expired, near] : []),
  ];
  const hasPreviewError = queries.some((q) => q.isError) || dashboard.isError;
  const isPreviewLoading =
    queries.some((q) => q.isLoading) ||
    balances.isPlaceholderData ||
    dashboard.isLoading;
  const total = balances.data?.total_count;
  const partial = page > 1 || hasNextNumberedPage(balances.data);
  const flaggedBatches = new Set(
    rows
      .filter(
        (row) =>
          row.quality_status !== 'AVAILABLE' ||
          (businessDate && isBatchExpired(row, businessDate)) ||
          (dashboard.legacy && isBatchExpired(row))
      )
      .map((row) => row.batch_id)
  );
  return {
    kpis: {
      overview: dashboard.data,
      loading: dashboard.isLoading,
      legacy: dashboard.legacy,
      activeLocations: locations.isError
        ? undefined
        : locations.data?.filter((l) => l.is_active).length,
      balances: pageRows,
      flaggedCount:
        pageRows && (businessDate || dashboard.legacy)
          ? flaggedBatches.size
          : undefined,
      partial,
    },
    pagination: partial
      ? {
          page,
          pageSize: STOCK_BALANCES_PAGE_SIZE,
          itemCount: total,
          hasNextPage: hasNextNumberedPage(balances.data),
          isDisabled: balances.isPlaceholderData,
          onPageChange: setPage,
        }
      : null,
    flaggedRows: [...flaggedRows.values()],
    hasPreviewError,
    isPreviewLoading,
    previewLimit: ALERT_PAGE_SIZE,
    retry: () => {
      dashboard.retry();
      for (const query of queries) if (query.isError) void query.refetch();
    },
  };
}

export function useStockBalancesState(branchId: string) {
  const [searchParams, setSearchParams] = useSearchParams();
  const [search, setSearch] = useState('');
  const debouncedSearch = useDebouncedValue(search, DEFAULT_DEBOUNCE_DELAY_MS);
  const [location, setLocation] = useState({ branchId, id: '' });
  const locationId = location.branchId === branchId ? location.id : '';
  const setLocationId = (id: string) => setLocation({ branchId, id });
  const [paging, setPaging] = useState<{ scope: string; page: number }>({
    scope: '',
    page: 1,
  });
  const [expandedIds, setExpandedIds] = useState<string[]>([]);

  const rawStockStatus = searchParams.get('stock_status');
  const stockStatus: InventoryStockStatusFilter | '' =
    isInventoryStockStatusFilter(rawStockStatus) ? rawStockStatus : '';

  const trimmedSearch = debouncedSearch.trim();
  const scopeKey = `${branchId}|${locationId}|${stockStatus}|${trimmedSearch}`;
  const page = paging.scope === scopeKey ? paging.page : 1;

  const balancesQ = useInventoryBalancesQuery({
    branch_id: branchId,
    location_id: locationId || undefined,
    search: trimmedSearch || undefined,
    stock_status: stockStatus || undefined,
    page,
    page_size: STOCK_BALANCES_PAGE_SIZE,
  });
  const showInitialSkeleton = useDelayedLoading(balancesQ.isLoading);
  const isUpdating = useDelayedLoading(balancesQ.isPlaceholderData);
  const locationsQ = useAllInventoryLocationsQuery({
    branch_id: branchId,
    include_inactive: true,
  });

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
      const location = locMap.get(balance.location_id);

      const entry = groups.get(balance.product_id) ?? { items: [] };
      entry.items.push({ balance, location });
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
    setExpandedIds((prev) =>
      prev.includes(productId)
        ? prev.filter((id) => id !== productId)
        : [...prev, productId]
    );
  };

  const clearFilters = () => {
    setSearch('');
    setLocationId('');
    if (searchParams.has('stock_status')) {
      const nextParams = new URLSearchParams(searchParams);
      nextParams.delete('stock_status');
      setSearchParams(nextParams, { replace: true });
    }
    setPaging({ scope: '', page: 1 });
  };

  const retry = () => {
    if (balancesQ.isError) void balancesQ.refetch();
    if (locationsQ.isError) void locationsQ.refetch();
  };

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
    isError: balancesQ.isError,
    supportRef: getServerSupportTraceId(balancesQ.error),
    lookupSupportRef: getServerSupportTraceId(locationsQ.error),
    hasLookupError: locationsQ.isError,
    clearFilters,
    handlePageChange,
    retry,
  };
}

export function useStorageLocationsState(branchId: string) {
  const { hasAnyRole, can, runtime } = useAuth();
  const hasWritePermission =
    hasAnyRole(['Admin', 'Pharmacist']) && can('inventory:write');
  const canWrite = hasWritePermission && runtime === 'Cloud';
  const readOnlyNotice = canWrite
    ? null
    : hasWritePermission
      ? {
          title: 'Cloud-only management',
          message:
            'Storage locations are managed on Cloud Hub and replicated automatically.',
        }
      : {
          title: 'Read-only access',
          message:
            'Your role can inspect branch storage locations, but only Admins and Pharmacists with inventory write permission can create or update them.',
        };

  const [sellableFilter, setSellableFilter] = useState<SellableFilter>('ALL');
  const [includeInactive, setIncludeInactive] = useState(false);
  const [paging, setPaging] = useState<{ scope: string; page: number }>({
    scope: '',
    page: 1,
  });
  const [modal, setModal] = useState<{
    open: boolean;
    location: InventoryLocation | null;
  }>({ open: false, location: null });
  const [togglingIds, setTogglingIds] = useState<string[]>([]);
  const togglingRef = useRef<Set<string>>(new Set());

  const scopeKey = `${branchId}|${sellableFilter}|${String(includeInactive)}`;
  const page = paging.scope === scopeKey ? paging.page : 1;

  const locationsQ = useInventoryLocationsQuery({
    branch_id: branchId,
    is_sellable:
      sellableFilter === 'ALL' ? undefined : sellableFilter === 'SELLABLE',
    include_inactive: includeInactive,
    page,
    page_size: STORAGE_LOCATIONS_PAGE_SIZE,
  });
  const showInitialSkeleton = useDelayedLoading(locationsQ.isLoading);
  const isUpdating = useDelayedLoading(locationsQ.isPlaceholderData);
  const patchMutation = usePatchInventoryLocationMutation();

  const totalCount = locationsQ.data?.total_count ?? null;
  const hasNextPage = hasNextNumberedPage(locationsQ.data);

  const handlePageChange = (nextPage: number) => {
    if (nextPage < 1) return;
    if (nextPage > page && !hasNextPage) return;
    setPaging({ scope: scopeKey, page: nextPage });
  };

  const handleToggleActive = async (
    location: InventoryLocation,
    nextActive: boolean
  ) => {
    if (!canWrite || togglingRef.current.has(location.location_id)) return;
    togglingRef.current.add(location.location_id);
    setTogglingIds((prev) =>
      prev.includes(location.location_id)
        ? prev
        : [...prev, location.location_id]
    );
    try {
      await patchMutation.mutateAsync({
        locationId: location.location_id,
        payload: { is_active: nextActive },
      });
      toast.success(
        `${location.name} marked ${nextActive ? 'active' : 'inactive'}`
      );
    } catch (error: unknown) {
      const msg = formatApiErrorMessage(
        error,
        'Unable to update location status.'
      );
      toast.error(msg, { supportRef: getServerSupportTraceId(error) });
    } finally {
      togglingRef.current.delete(location.location_id);
      setTogglingIds((prev) =>
        prev.filter((id) => id !== location.location_id)
      );
    }
  };

  return {
    canWrite,
    readOnlyNotice,
    sellableFilter,
    setSellableFilter,
    includeInactive,
    setIncludeInactive,
    page,
    totalCount,
    hasNextPage,
    locations: locationsQ.data?.items ?? [],
    isLoading: locationsQ.isLoading,
    showInitialSkeleton,
    isUpdating,
    paginationProps: {
      page,
      pageSize: STORAGE_LOCATIONS_PAGE_SIZE,
      itemCount: totalCount,
      hasNextPage,
      isDisabled: locationsQ.isPlaceholderData,
      onPageChange: handlePageChange,
    },
    isError: locationsQ.isError,
    supportRef: getServerSupportTraceId(locationsQ.error),
    retry: () => void locationsQ.refetch(),
    modal,
    openCreateModal: () => setModal({ open: true, location: null }),
    openEditModal: (location: InventoryLocation) =>
      setModal({ open: true, location }),
    closeModal: () => setModal({ open: false, location: null }),
    togglingIds,
    handlePageChange,
    handleToggleActive,
  };
}

export interface UseLocationModalFormOptions {
  branchId: string;
  location: InventoryLocation | null;
  onClose: () => void;
}

const DEFAULT_EDIT_LOCATION_VALUES: EditLocationFormValues = {
  name: '',
  is_sellable: true,
  is_active: true,
};

export function useLocationModalForm({
  branchId,
  location,
  onClose,
}: UseLocationModalFormOptions) {
  const isEdit = location !== null;
  const createMutation = useCreateInventoryLocationMutation();
  const patchMutation = usePatchInventoryLocationMutation();
  const isPending = createMutation.isPending || patchMutation.isPending;
  const [submitError, setSubmitError] = useState<ErrorFeedback | null>(null);

  const editSchema = useMemo(
    () => createEditLocationFormSchema(location?.location_type ?? 'SELLABLE'),
    [location?.location_type]
  );

  const createForm = useForm<CreateLocationFormValues>({
    resolver: zodResolver(createLocationFormSchema),
    mode: 'onTouched',
    defaultValues: DEFAULT_LOCATION_FORM_VALUES,
  });

  const editForm = useForm<EditLocationFormValues>({
    resolver: zodResolver(editSchema),
    mode: 'onTouched',
    defaultValues: location
      ? locationDtoToFormValues(location)
      : DEFAULT_EDIT_LOCATION_VALUES,
  });

  const watchedCreateType = useWatch({
    control: createForm.control,
    name: 'location_type',
  });
  const watchedCreateSellable = useWatch({
    control: createForm.control,
    name: 'is_sellable',
  });
  const watchedEditSellable = useWatch({
    control: editForm.control,
    name: 'is_sellable',
  });
  const watchedEditActive = useWatch({
    control: editForm.control,
    name: 'is_active',
  });

  const handleClose = () => {
    if (!isPending) onClose();
  };

  const handleCreateSubmit = createForm.handleSubmit(async (values) => {
    if (isPending) return;
    setSubmitError(null);
    try {
      await createMutation.mutateAsync({
        payload: toCreateLocationPayload(values, branchId),
      });
      toast.success(`Location "${values.name.trim()}" created`);
      createForm.reset(DEFAULT_LOCATION_FORM_VALUES);
      onClose();
    } catch (error: unknown) {
      const formError = applyCreateLocationFormApiError(
        error,
        createForm.setError
      );
      if (formError) {
        setSubmitError(errorFeedback(error, formError));
      }
    }
  });

  const handleEditSubmit = editForm.handleSubmit(async (values) => {
    if (!location || isPending || !editForm.formState.isDirty) return;
    setSubmitError(null);
    try {
      await patchMutation.mutateAsync({
        locationId: location.location_id,
        payload: toLocationPatchPayload(values),
      });
      toast.success(`Location "${values.name.trim()}" updated`);
      onClose();
    } catch (error: unknown) {
      const formError = applyEditLocationFormApiError(error, editForm.setError);
      if (formError) {
        setSubmitError(errorFeedback(error, formError));
      }
    }
  });

  return {
    isEdit,
    isPending,
    isDirty: isEdit ? editForm.formState.isDirty : createForm.formState.isDirty,
    submitError,
    locationType: isEdit ? location.location_type : watchedCreateType,
    isSellable: isEdit ? watchedEditSellable : watchedCreateSellable,
    isActive: watchedEditActive,
    createRegister: createForm.register,
    editRegister: editForm.register,
    onCreateLocationTypeChange: (nextType: string) => {
      createForm.setValue('is_sellable', nextType === 'SELLABLE', {
        shouldValidate: true,
        shouldDirty: true,
      });
    },
    onIsSellableChange: (checked: boolean) => {
      if (isEdit) {
        editForm.setValue('is_sellable', checked, {
          shouldDirty: true,
          shouldValidate: true,
        });
      } else {
        createForm.setValue('is_sellable', checked, {
          shouldDirty: true,
          shouldValidate: true,
        });
      }
    },
    onIsActiveChange: (checked: boolean) => {
      editForm.setValue('is_active', checked, {
        shouldDirty: true,
        shouldValidate: true,
      });
    },
    errors: isEdit
      ? {
          name: editForm.formState.errors.name?.message,
          is_sellable: editForm.formState.errors.is_sellable?.message,
          is_active: editForm.formState.errors.is_active?.message,
        }
      : {
          location_code: createForm.formState.errors.location_code?.message,
          name: createForm.formState.errors.name?.message,
          location_type: createForm.formState.errors.location_type?.message,
          is_sellable: createForm.formState.errors.is_sellable?.message,
        },
    handleClose,
    handleFormSubmit: isEdit ? handleEditSubmit : handleCreateSubmit,
  };
}
