import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import { hasNextNumberedPage } from '../../../lib/api/pagination';
import { useSalesReturnsQuery } from './useSalesReturns';
import {
  filterReturnsBySearch,
  type useSalesReturnsHistoryFilters,
} from './useSalesReturnsHistoryFilters';

type SalesReturnsHistoryFilters = ReturnType<
  typeof useSalesReturnsHistoryFilters
>;

/**
 * Loads `GET /api/v1/sales-returns` for the history filters and derives the
 * visible rows: server pages for UUID/no search, or a client-filtered
 * `page_size: 200` window for refund-status and non-UUID text searches.
 */
export function useSalesReturnsHistoryList(
  filters: SalesReturnsHistoryFilters
) {
  const returnsQuery = useSalesReturnsQuery(filters.queryParams);
  const showSkeleton = useDelayedLoading(returnsQuery.isPending);
  const isUpdating = useDelayedLoading(
    returnsQuery.isPlaceholderData || filters.isSearchPending
  );
  const pageData = returnsQuery.data;
  const items = filterReturnsBySearch(
    (pageData?.items ?? []).filter(
      (item) =>
        filters.refundStatusFilter === 'ALL' ||
        item.refund_status === filters.refundStatusFilter
    ),
    filters.clientSearch
  );
  const hasNextPage = hasNextNumberedPage(pageData);
  const showPagination =
    !filters.loadsFullWindow &&
    !returnsQuery.isPending &&
    !returnsQuery.isError &&
    pageData !== undefined &&
    (items.length > 0 || filters.page > 1 || hasNextPage);
  const searchWindowLimited =
    filters.clientSearch !== '' &&
    pageData !== undefined &&
    pageData.total_count > pageData.items.length;

  return {
    returnsQuery,
    pageData,
    items,
    showSkeleton,
    isUpdating,
    hasNextPage,
    showPagination,
    searchWindowLimited,
  };
}
