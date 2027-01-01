import { useEffect, useMemo, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import {
  DEFAULT_DEBOUNCE_DELAY_MS,
  useDebouncedValue,
} from '../../../hooks/useDebouncedValue';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import {
  hasNextNumberedPage,
  MAX_PAGE_SIZE,
} from '../../../lib/api/pagination';
import { useSalesOrdersQuery } from './useSalesOrders';
import {
  SALES_ORDERS_PAGE_SIZE,
  parseOrderStatusFilter,
  type OrderStatusFilter,
} from '../schemas/salesOrderSchema';

export function useOrdersHistoryPanel(
  initialBranchId: string,
  showBranchFilter: boolean,
  onVisibleRowsChange?: (rows: readonly { branch_id: string }[]) => void
) {
  const [searchParams] = useSearchParams();
  const [branchId, setBranchId] = useState<string>(initialBranchId);
  const [searchTerm, setSearchTerm] = useState<string>('');
  const debouncedSearch = useDebouncedValue(
    searchTerm.trim(),
    DEFAULT_DEBOUNCE_DELAY_MS
  );
  const isSearchPending = searchTerm.trim() !== debouncedSearch;
  const isOrderSearchActive = debouncedSearch.length > 0;
  const [status, setStatus] = useState<OrderStatusFilter>(() =>
    parseOrderStatusFilter(searchParams.get('status') ?? '')
  );
  const [fromDate, setFromDate] = useState<string>('');
  const [toDate, setToDate] = useState<string>('');
  const [page, setPage] = useState<number>(1);

  const ordersQuery = useSalesOrdersQuery({
    branch_id: branchId || undefined,
    status: status === 'ALL' ? undefined : status,
    from_date: fromDate || undefined,
    to_date: toDate || undefined,
    page: isOrderSearchActive ? 1 : page,
    page_size: isOrderSearchActive ? MAX_PAGE_SIZE : SALES_ORDERS_PAGE_SIZE,
  });

  const showSkeleton = useDelayedLoading(ordersQuery.isPending);
  const isUpdating = useDelayedLoading(
    ordersQuery.isPlaceholderData || isSearchPending
  );

  const queryItems = ordersQuery.data?.items;
  const items = useMemo(() => {
    const rows = queryItems ?? [];
    if (!isOrderSearchActive) return rows;
    const needle = debouncedSearch.toLowerCase();
    return rows.filter((row) => row.order_no.toLowerCase().includes(needle));
  }, [debouncedSearch, isOrderSearchActive, queryItems]);

  useEffect(() => {
    if (queryItems) onVisibleRowsChange?.(queryItems);
  }, [queryItems, onVisibleRowsChange]);

  const totalCount = isOrderSearchActive
    ? items.length
    : (ordersQuery.data?.total_count ?? null);
  const hasNextPage = isOrderSearchActive
    ? false
    : hasNextNumberedPage(ordersQuery.data);
  const searchWindowLimited =
    isOrderSearchActive &&
    ordersQuery.data !== undefined &&
    ordersQuery.data.total_count > ordersQuery.data.items.length;
  const hasActiveFilters =
    (showBranchFilter && branchId !== initialBranchId) ||
    searchTerm.trim() !== '' ||
    status !== 'ALL' ||
    fromDate !== '' ||
    toDate !== '';

  const handleClearFilters = () => {
    setBranchId(initialBranchId);
    setSearchTerm('');
    setStatus('ALL');
    setFromDate('');
    setToDate('');
    setPage(1);
  };

  return {
    branchId,
    setBranchId,
    searchTerm,
    setSearchTerm,
    isSearchPending,
    isOrderSearchActive,
    status,
    setStatus,
    fromDate,
    setFromDate,
    toDate,
    setToDate,
    page,
    setPage,
    ordersQuery,
    showSkeleton,
    isUpdating,
    items,
    totalCount,
    hasNextPage,
    searchWindowLimited,
    hasActiveFilters,
    handleClearFilters,
  };
}
