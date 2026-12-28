import { useMemo, useState } from 'react';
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
} from '../../../lib/api/pagination';
import { extractBarcodeSearchTerm } from '../../../lib/barcode/gs1Parser';
import type { BatchQualityStatus } from '../../../types/api';
import { useAllProductsQuery } from '../../products';
import { useInventoryBatchesQuery } from './useInventoryQueries';

export const BATCH_AUDIT_PAGE_SIZE = DEFAULT_PAGE_SIZE;

export const BATCH_QUALITY_FILTER_OPTIONS = [
  { value: '', label: 'All quality statuses' },
  { value: 'AVAILABLE', label: 'Available' },
  { value: 'QUARANTINED', label: 'Quarantined' },
  { value: 'EXPIRED', label: 'Expired' },
  { value: 'RECALLED', label: 'Recalled' },
] as const;

export function isBatchQualityStatusFilter(
  value: string
): value is BatchQualityStatus {
  return (
    value === 'AVAILABLE' ||
    value === 'QUARANTINED' ||
    value === 'EXPIRED' ||
    value === 'RECALLED'
  );
}

export function useBatchAuditState() {
  const { can } = useAuth();
  const canRead = can('inventory:read');
  const [search, setSearch] = useState('');
  const debouncedSearch = useDebouncedValue(search, DEFAULT_DEBOUNCE_DELAY_MS);
  const [status, setStatus] = useState<BatchQualityStatus | ''>('');
  const [expiringBefore, setExpiringBefore] = useState('');
  const [paging, setPaging] = useState<{ scope: string; page: number }>({
    scope: '',
    page: 1,
  });

  const effectiveSearch = extractBarcodeSearchTerm(debouncedSearch);
  const scopeKey = `${status}|${expiringBefore}|${effectiveSearch}`;
  const page = paging.scope === scopeKey ? paging.page : 1;

  const batchesQuery = useInventoryBatchesQuery(
    {
      search: effectiveSearch || undefined,
      status: status || undefined,
      expiring_before: expiringBefore || undefined,
      page,
      page_size: BATCH_AUDIT_PAGE_SIZE,
    },
    { enabled: canRead }
  );
  const productsQuery = useAllProductsQuery(
    { include_inactive: true },
    { enabled: canRead }
  );

  const productById = useMemo(
    () =>
      new Map(
        (productsQuery.data ?? []).map((product) => [
          product.product_id,
          product,
        ])
      ),
    [productsQuery.data]
  );

  const showInitialSkeleton = useDelayedLoading(batchesQuery.isLoading);
  const isUpdating = useDelayedLoading(batchesQuery.isPlaceholderData);
  const items = batchesQuery.data?.items ?? [];
  const totalCount = batchesQuery.data?.total_count ?? null;
  const hasNextPage = hasNextNumberedPage(batchesQuery.data);
  const hasFilters =
    search.trim().length > 0 || status !== '' || expiringBefore !== '';

  const handleStatusChange = (value: string) => {
    setStatus(isBatchQualityStatusFilter(value) ? value : '');
  };

  const handlePageChange = (nextPage: number) => {
    if (nextPage < 1) return;
    if (nextPage > page && !hasNextPage) return;
    setPaging({ scope: scopeKey, page: nextPage });
  };

  const clearFilters = () => {
    setSearch('');
    setStatus('');
    setExpiringBefore('');
    setPaging({ scope: '', page: 1 });
  };

  const retryLookups = () => {
    if (productsQuery.isError) {
      void productsQuery.refetch();
    }
  };

  const retry = () => {
    void batchesQuery.refetch();
    retryLookups();
  };

  const errorFeedback = batchesQuery.isError
    ? queryErrorFeedback(batchesQuery.error, {
        fallbackTitle: 'Could not load batches',
        fallbackMessage: 'Unable to retrieve batch audit records.',
      })
    : null;
  const lookupErrorFeedback = productsQuery.isError
    ? queryErrorFeedback(productsQuery.error, {
        fallbackTitle: 'Product details unavailable',
        fallbackMessage:
          'Batch records are shown, but product names could not be loaded.',
      })
    : null;

  return {
    canRead,
    search,
    setSearch,
    status,
    handleStatusChange,
    expiringBefore,
    setExpiringBefore,
    items,
    productById,
    page,
    totalCount,
    hasNextPage,
    showPagination:
      items.length > 0 ||
      page > 1 ||
      (totalCount !== null && totalCount > BATCH_AUDIT_PAGE_SIZE),
    paginationProps: {
      page,
      pageSize: BATCH_AUDIT_PAGE_SIZE,
      itemCount: totalCount,
      hasNextPage,
      isDisabled: batchesQuery.isPlaceholderData,
      onPageChange: handlePageChange,
    },
    hasFilters,
    isLoading: batchesQuery.isLoading,
    showInitialSkeleton,
    isUpdating,
    isRetrying: batchesQuery.isFetching,
    isError: batchesQuery.isError,
    errorFeedback,
    errorMessage: errorFeedback?.message ?? null,
    supportRef: errorFeedback?.supportRef,
    hasLookupError: productsQuery.isError,
    lookupErrorFeedback,
    lookupErrorMessage: lookupErrorFeedback?.message ?? null,
    lookupSupportRef: lookupErrorFeedback?.supportRef,
    isRetryingLookups: productsQuery.isFetching,
    retryLookups,
    clearFilters,
    retry,
  };
}
