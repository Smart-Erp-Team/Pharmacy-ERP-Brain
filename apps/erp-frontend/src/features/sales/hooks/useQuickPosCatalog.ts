import {
  useCallback,
  useEffect,
  useState,
  type FormEvent,
  type RefObject,
} from 'react';
import {
  DEFAULT_DEBOUNCE_DELAY_MS,
  useDebouncedValue,
} from '../../../hooks/useDebouncedValue';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import { queryErrorFeedback } from '../../../lib/api/errorFormatting';
import type { Product } from '../../../types/api';
import { useProductsQuery } from '../../products';
import {
  hasGs1PrefixOrControl,
  isBarcodeLikeQuery,
  usePosBarcodeLookup,
} from './usePosBarcodeLookup';
import type { PosScanMetadata } from './usePosStagingQueue';

export const QUICK_POS_CATALOG_PAGE_SIZE = 25;

export function useQuickPosCatalog(
  branchId: string,
  scannerEnabled: boolean,
  searchInputRef: RefObject<HTMLInputElement | null>,
  onAddProduct: (
    product: Product,
    scanMetadata?: PosScanMetadata | null
  ) => boolean | 'pending' | void
) {
  const [searchInput, setSearchInput] = useState('');
  const [page, setPage] = useState(1);

  useEffect(() => {
    searchInputRef.current?.focus();
  }, [searchInputRef]);

  const resetAndFocusSearch = useCallback(() => {
    setSearchInput('');
    setPage(1);
    searchInputRef.current?.focus();
  }, [searchInputRef]);

  const { resolveCode } = usePosBarcodeLookup({
    activeBranchId: branchId || null,
    searchInputRef,
    enabled: scannerEnabled,
    enqueueProduct: onAddProduct,
    onResetSearch: resetAndFocusSearch,
  });

  const trimmed = searchInput.trim();
  const debouncedSearch = useDebouncedValue(
    hasGs1PrefixOrControl(trimmed) ? '' : trimmed,
    DEFAULT_DEBOUNCE_DELAY_MS
  );
  const productsQuery = useProductsQuery({
    search: debouncedSearch || undefined,
    include_inactive: false,
    page,
    page_size: QUICK_POS_CATALOG_PAGE_SIZE,
  });
  const showSkeleton = useDelayedLoading(productsQuery.isPending);
  const isUpdating = useDelayedLoading(productsQuery.isPlaceholderData);
  const activeProducts = (productsQuery.data?.items ?? []).filter(
    (product) => product.is_active
  );
  const totalCount = productsQuery.data?.total_count ?? null;
  const hasNextPage =
    Boolean(productsQuery.data?.next_cursor) ||
    (typeof totalCount === 'number' &&
      page * QUICK_POS_CATALOG_PAGE_SIZE < totalCount);
  const showPagination =
    !productsQuery.isPending &&
    !productsQuery.isError &&
    (activeProducts.length > 0 || page > 1 || hasNextPage);

  const catalogError = productsQuery.isError
    ? queryErrorFeedback(productsQuery.error, {
        fallbackTitle: 'Could not load medicines',
        fallbackMessage: 'Unable to search catalog right now.',
      })
    : null;

  const handleSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (isBarcodeLikeQuery(trimmed)) {
      void resolveCode(trimmed);
    }
  };

  return {
    searchInput,
    setSearchInput,
    page,
    setPage,
    resetAndFocusSearch,
    productsQuery,
    showSkeleton,
    isUpdating,
    activeProducts,
    totalCount,
    hasNextPage,
    showPagination,
    catalogError,
    handleSubmit,
  };
}
