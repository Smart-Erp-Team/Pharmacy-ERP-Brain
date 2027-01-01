import { useCallback, useState, type FormEvent, type RefObject } from 'react';
import { useAuth } from '../../../hooks/useAuth';
import {
  DEFAULT_DEBOUNCE_DELAY_MS,
  useDebouncedValue,
} from '../../../hooks/useDebouncedValue';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import type { Product } from '../../../types/api';
import { useProductsQuery } from '../../products';
import {
  hasGs1PrefixOrControl,
  isBarcodeLikeQuery,
  usePosBarcodeLookup,
} from './usePosBarcodeLookup';
import { usePosStagingQueue } from './usePosStagingQueue';

export const CATALOG_PICKER_PAGE_SIZE = 25;

export function useCatalogPickerController(
  searchInputRef: RefObject<HTMLInputElement | null>,
  scannerEnabled = true
) {
  const { activeBranchId } = useAuth();
  const [searchInput, setSearchInput] = useState('');
  const [flushedSearch, setFlushedSearch] = useState<string | null>(null);
  const [page, setPage] = useState(1);
  const queue = usePosStagingQueue();

  const resetAndFocusSearch = useCallback(() => {
    setSearchInput('');
    setFlushedSearch(null);
    setPage(1);
    searchInputRef.current?.focus();
  }, [searchInputRef]);

  const { resolveCode, isResolving } = usePosBarcodeLookup({
    activeBranchId,
    searchInputRef,
    enabled: scannerEnabled,
    enqueueProduct: queue.enqueueProduct,
    onResetSearch: resetAndFocusSearch,
  });

  const trimmedInput = searchInput.trim();
  const debouncedSearch = useDebouncedValue(
    hasGs1PrefixOrControl(trimmedInput) ? '' : trimmedInput,
    DEFAULT_DEBOUNCE_DELAY_MS
  );
  const activeSearch =
    flushedSearch === trimmedInput ? flushedSearch : debouncedSearch;

  const productsQuery = useProductsQuery({
    search: activeSearch || undefined,
    include_inactive: false,
    page,
    page_size: CATALOG_PICKER_PAGE_SIZE,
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
      page * CATALOG_PICKER_PAGE_SIZE < totalCount);

  const handleSearchChange = useCallback(
    (nextValue: string) => {
      setSearchInput(nextValue);
      setPage(1);
      if (flushedSearch !== null && nextValue.trim() !== flushedSearch) {
        setFlushedSearch(null);
      }
    },
    [flushedSearch]
  );

  const handleSearchSubmit = useCallback(
    (event: FormEvent<HTMLFormElement>) => {
      event.preventDefault();
      if (isBarcodeLikeQuery(trimmedInput)) {
        void resolveCode(trimmedInput);
        return;
      }
      setPage(1);
      setFlushedSearch(trimmedInput);
    },
    [resolveCode, trimmedInput]
  );

  const handleSelectProduct = useCallback(
    (product: Product) => {
      queue.enqueueProduct(product);
      resetAndFocusSearch();
    },
    [queue, resetAndFocusSearch]
  );

  return {
    searchInput,
    isResolving,
    productsQuery,
    showSkeleton,
    isUpdating,
    activeProducts,
    page,
    pageSize: CATALOG_PICKER_PAGE_SIZE,
    totalCount,
    hasNextPage,
    onPageChange: setPage,
    queue,
    resetAndFocusSearch,
    handleSearchChange,
    handleSearchSubmit,
    handleSelectProduct,
    focusSearch: () => searchInputRef.current?.focus(),
  };
}
