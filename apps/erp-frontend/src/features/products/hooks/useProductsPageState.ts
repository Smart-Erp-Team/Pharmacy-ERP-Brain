import { isPlainRecord } from '../../../lib/api/normalizers';
import { useLocation, useSearchParams } from 'react-router-dom';
import {
  getServerSupportTraceId,
  type ErrorFeedback,
} from '../../../lib/api/errorFormatting';
import { formatCatalogMutationError } from '../schemas/catalogErrorMapper';
import { useEffect, useMemo, useRef, useState } from 'react';
import { toast } from '../../../lib/toast';
import type { EntityStatusFilter } from '../../../components/ui/StatusFilterControl';
import { useAuth } from '../../../hooks/useAuth';
import { canWriteCatalog as checkCanWriteCatalog } from '../../../lib/auth/permissions';
import {
  DEFAULT_DEBOUNCE_DELAY_MS,
  useDebouncedValue,
} from '../../../hooks/useDebouncedValue';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import { extractBarcodeSearchTerm } from '../../../lib/barcode/gs1Parser';
import {
  hasNextNumberedPage,
  DEFAULT_PAGE,
  DEFAULT_PAGE_SIZE,
  MAX_PAGE_SIZE,
} from '../../../lib/api/pagination';
import type { Product, ProductCategory } from '../../../types/api';
import {
  buildCategoryTree,
  type CategoryTreeNode,
} from '../schemas/categorySchema';
import { readProductLink } from '../schemas/productSchema';
import type { ProductDetailsTabSlug } from '../components/productDetailsTabs';
import { usePatchProductMutation } from './useCatalogMutations';
import {
  useAllProductCategoriesQuery,
  useProductsQuery,
} from './useCatalogQueries';

export { buildEligibleParentOptions, useCategoryForm } from './useCategoryForm';
export {
  buildEligibleBaseUomOptions,
  buildProductCategoryOptions,
  EDIT_PRODUCT_TEXT_FIELDS,
  useCreateProductForm,
  useEditProductForm,
  type ProductCategoryOptionsConfig,
} from './useProductForms';

export const PRODUCTS_PAGE_SIZE = DEFAULT_PAGE_SIZE;

export interface UseProductsPageStateOptions {
  pageSize?: number;
}

export interface CategoryModalState {
  open: boolean;
  category: ProductCategory | null;
}

export interface ProductModalState {
  mode: 'create' | 'edit' | null;
  product: Product | null;
}

export type { ProductDetailsTabSlug };

const PRODUCT_DETAILS_TAB_SLUGS: readonly ProductDetailsTabSlug[] = [
  'info',
  'uoms',
  'reorder',
  'forecast',
];

const GUID_PATTERN = /^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/;
const NIL_GUID = '00000000-0000-0000-0000-000000000000';

function readProductTabSlug(
  params: URLSearchParams
): ProductDetailsTabSlug | null {
  const raw = params.get('tab')?.trim().toLowerCase() ?? '';
  return PRODUCT_DETAILS_TAB_SLUGS.find((slug) => slug === raw) ?? null;
}

function readProductBranchId(
  params: URLSearchParams,
  canAccessBranch: (branchId: string) => boolean
): string | null {
  const raw = params.get('branchId')?.trim().toLowerCase() ?? '';
  if (!raw || !GUID_PATTERN.test(raw) || raw === NIL_GUID) {
    return null;
  }
  return canAccessBranch(raw) ? raw : null;
}

function readCatalogEntryState(
  entry: unknown,
  scope: string
): Record<string, unknown> | undefined {
  return isPlainRecord(entry) &&
    isPlainRecord(entry.catalog) &&
    entry.catalog.scope === scope
    ? entry.catalog
    : undefined;
}

function readStatusFilter(
  catalog: Record<string, unknown> | undefined
): EntityStatusFilter {
  if (
    catalog?.statusFilter === 'active' ||
    catalog?.statusFilter === 'inactive' ||
    catalog?.statusFilter === 'all'
  ) {
    return catalog.statusFilter;
  }
  return catalog?.includeInactive === true ? 'all' : 'active';
}

export function useProductsPageState(
  options: UseProductsPageStateOptions = {}
) {
  const pageSize = options.pageSize ?? PRODUCTS_PAGE_SIZE;
  const { runtime, currentUser, activeNode, isInitializing, canAccessBranch } =
    useAuth();
  const scope = JSON.stringify([
    activeNode,
    runtime,
    currentUser?.organization_id,
    currentUser?.user_id,
  ]);

  const canWriteCatalog = checkCanWriteCatalog(runtime, currentUser);
  const isBranchLocal = runtime === 'BranchLocal';

  const [params, setParams] = useSearchParams();
  const selectedProductId = readProductLink(params);
  const initialDetailsTab = selectedProductId
    ? readProductTabSlug(params)
    : null;
  const initialDetailsBranchId = selectedProductId
    ? readProductBranchId(params, canAccessBranch)
    : null;
  const location = useLocation();
  const catalog =
    selectedProductId && currentUser
      ? readCatalogEntryState(location.state, scope)
      : undefined;

  const [searchTerm, setSearchTerm] = useState(
    typeof catalog?.searchTerm === 'string' ? catalog.searchTerm : ''
  );
  const [selectedCategoryId, setSelectedCategoryId] = useState(
    typeof catalog?.selectedCategoryId === 'string'
      ? catalog.selectedCategoryId
      : ''
  );
  const [statusFilter, setStatusFilter] = useState<EntityStatusFilter>(() =>
    readStatusFilter(catalog)
  );
  const includeInactive = statusFilter !== 'active';
  const isInactiveOnly = statusFilter === 'inactive';

  const normalizedSearch = searchTerm.trim();
  const debouncedSearch = useDebouncedValue(
    normalizedSearch,
    DEFAULT_DEBOUNCE_DELAY_MS
  );
  const effectiveSearch = extractBarcodeSearchTerm(debouncedSearch);
  const scopeKey = `${effectiveSearch}|${selectedCategoryId}|${statusFilter}`;
  const [paging, setPaging] = useState<{ scope: string; page: number }>({
    scope: scopeKey,
    page:
      typeof catalog?.page === 'number' &&
      Number.isSafeInteger(catalog.page) &&
      catalog.page > 0
        ? catalog.page
        : DEFAULT_PAGE,
  });
  const effectivePage = paging.scope === scopeKey ? paging.page : DEFAULT_PAGE;

  // Re-sync browser history filter state on back/forward navigation.
  const lastLocationKeyRef = useRef(location.key);
  useEffect(() => {
    if (lastLocationKeyRef.current === location.key) return;
    lastLocationKeyRef.current = location.key;
    const restored = currentUser
      ? readCatalogEntryState(location.state, scope)
      : undefined;
    if (!restored) return;
    const nextSearch =
      typeof restored.searchTerm === 'string' ? restored.searchTerm : '';
    const nextCategory =
      typeof restored.selectedCategoryId === 'string'
        ? restored.selectedCategoryId
        : '';
    const nextStatus = readStatusFilter(restored);
    const nextPage =
      typeof restored.page === 'number' &&
      Number.isSafeInteger(restored.page) &&
      restored.page > 0
        ? restored.page
        : DEFAULT_PAGE;
    const timer = window.setTimeout(() => {
      setSearchTerm(nextSearch);
      setSelectedCategoryId(nextCategory);
      setStatusFilter(nextStatus);
      setPaging({
        scope: `${nextSearch.trim()}|${nextCategory}|${nextStatus}`,
        page: nextPage,
      });
    }, 0);
    return () => window.clearTimeout(timer);
  }, [currentUser, location.key, location.state, scope]);

  useEffect(() => {
    return () => {
      setPaging((current) =>
        current.page === DEFAULT_PAGE
          ? current
          : { scope: '', page: DEFAULT_PAGE }
      );
    };
  }, [scopeKey]);

  function setSelectedProductId(id: string | null) {
    const next = new URLSearchParams(params);
    if (id === null) {
      next.delete('productId');
      next.delete('tab');
      next.delete('branchId');
    } else {
      next.set('productId', id);
    }
    setParams(next, {
      replace: id === null,
      state:
        id === null
          ? null
          : {
              catalog: {
                scope,
                searchTerm,
                selectedCategoryId,
                statusFilter,
                includeInactive,
                page: effectivePage,
              },
            },
    });
  }

  const [categoryModalEntry, setCategoryModalEntry] = useState<
    CategoryModalState & { scope: string }
  >({ open: false, category: null, scope: '' });
  const [productModalEntry, setProductModalEntry] = useState<
    ProductModalState & { scope: string }
  >({ mode: null, product: null, scope: '' });
  const [togglingProductIds, setTogglingProductIds] = useState<string[]>([]);
  const [pendingStatusChange, setPendingStatusChange] = useState<{
    product: Product;
    nextActive: boolean;
  } | null>(null);
  const [statusChangeError, setStatusChangeError] =
    useState<ErrorFeedback | null>(null);
  const togglingIdsRef = useRef<Set<string>>(new Set());

  const modalScope = JSON.stringify([
    scope,
    selectedProductId,
    canWriteCatalog,
  ]);
  const categoryModalState: CategoryModalState =
    categoryModalEntry.scope === modalScope
      ? {
          open: categoryModalEntry.open,
          category: categoryModalEntry.category,
        }
      : { open: false, category: null };
  const productModalState: ProductModalState =
    productModalEntry.scope === modalScope
      ? {
          mode: productModalEntry.mode,
          product: productModalEntry.product,
        }
      : { mode: null, product: null };

  const setCategoryModalState = (next: CategoryModalState) => {
    setCategoryModalEntry({ ...next, scope: modalScope });
  };
  const setProductModalState = (next: ProductModalState) => {
    setProductModalEntry({ ...next, scope: modalScope });
  };

  const actionParam = params.get('action');
  useEffect(() => {
    if (actionParam !== 'create' || isInitializing) {
      return;
    }
    const timer = window.setTimeout(() => {
      if (canWriteCatalog && selectedProductId === null) {
        setProductModalEntry({
          mode: 'create',
          product: null,
          scope: modalScope,
        });
      }
      const next = new URLSearchParams(params);
      next.delete('action');
      setParams(next, { replace: true });
    }, 0);
    return () => window.clearTimeout(timer);
  }, [
    actionParam,
    canWriteCatalog,
    isInitializing,
    modalScope,
    params,
    selectedProductId,
    setParams,
  ]);

  const categoriesQuery = useAllProductCategoriesQuery(
    { include_inactive: true },
    { enabled: selectedProductId !== '' }
  );
  const productsQuery = useProductsQuery(
    {
      page: isInactiveOnly ? DEFAULT_PAGE : effectivePage,
      page_size: isInactiveOnly ? MAX_PAGE_SIZE : pageSize,
      search: effectiveSearch || undefined,
      category_id: selectedCategoryId || undefined,
      include_inactive: includeInactive,
    },
    { enabled: selectedProductId === null }
  );
  const isProductsUpdating = useDelayedLoading(productsQuery.isPlaceholderData);
  const patchProductMutation = usePatchProductMutation();

  const categories = useMemo(
    () => categoriesQuery.data ?? [],
    [categoriesQuery.data]
  );
  const rawProducts = useMemo(
    () => productsQuery.data?.items ?? [],
    [productsQuery.data?.items]
  );
  const inactiveProducts = useMemo(
    () => (isInactiveOnly ? rawProducts.filter((item) => !item.is_active) : []),
    [isInactiveOnly, rawProducts]
  );
  const products = useMemo(() => {
    if (!isInactiveOnly) return rawProducts;
    const start = (effectivePage - 1) * pageSize;
    return inactiveProducts.slice(start, start + pageSize);
  }, [effectivePage, inactiveProducts, isInactiveOnly, pageSize, rawProducts]);
  const totalCount = isInactiveOnly
    ? productsQuery.data
      ? inactiveProducts.length
      : null
    : productsQuery.data
      ? productsQuery.data.total_count
      : null;
  const hasNextPage = isInactiveOnly
    ? effectivePage * pageSize < inactiveProducts.length
    : hasNextNumberedPage(productsQuery.data);

  // Auto-clamp empty Page-2+ back to the last non-empty page when totalCount > 0.
  useEffect(() => {
    if (
      !productsQuery.isPlaceholderData &&
      productsQuery.isSuccess &&
      effectivePage > DEFAULT_PAGE &&
      products.length === 0 &&
      (totalCount ?? 0) > 0
    ) {
      const clampedPage = Math.max(
        DEFAULT_PAGE,
        Math.ceil((totalCount ?? 0) / Math.max(1, pageSize))
      );
      if (clampedPage < effectivePage) {
        const timer = window.setTimeout(
          () => setPaging({ scope: scopeKey, page: clampedPage }),
          0
        );
        return () => window.clearTimeout(timer);
      }
    }
  }, [
    effectivePage,
    pageSize,
    products.length,
    productsQuery.isPlaceholderData,
    productsQuery.isSuccess,
    scopeKey,
    totalCount,
  ]);

  const categoryTree: readonly CategoryTreeNode[] = useMemo(
    () => buildCategoryTree(categories, { includeInactive }),
    [categories, includeInactive]
  );

  const categoryNameById: ReadonlyMap<string, string> = useMemo(() => {
    const map = new Map<string, string>();
    if (categoriesQuery.isError) return map;
    for (const category of categories) {
      map.set(category.category_id, category.name);
    }
    return map;
  }, [categories, categoriesQuery.isError]);

  const getCategoryName = (categoryId: string): string => {
    if (categoriesQuery.isError) return 'Category unavailable';
    if (categoriesQuery.isPending) return 'Loading category...';
    return categoryNameById.get(categoryId) ?? 'Category unavailable';
  };

  const resetPagination = () => {
    setPaging((prev) =>
      prev.page === DEFAULT_PAGE ? prev : { ...prev, page: DEFAULT_PAGE }
    );
  };

  const handleSearchChange = (nextSearch: string) => setSearchTerm(nextSearch);
  const handleCategoryChange = (nextCategoryId: string) => {
    setSelectedCategoryId(nextCategoryId);
    resetPagination();
  };
  const handleCategorySelect = (categoryId: string) => {
    handleCategoryChange(selectedCategoryId === categoryId ? '' : categoryId);
  };
  const handleStatusFilterChange = (nextStatus: EntityStatusFilter) => {
    setStatusFilter(nextStatus);
    if (nextStatus === 'active' && selectedCategoryId) {
      const selected = categories.find(
        (item) => item.category_id === selectedCategoryId
      );
      if (selected && !selected.is_active) setSelectedCategoryId('');
    }
    resetPagination();
  };
  const resetFilters = () => {
    setSearchTerm('');
    setSelectedCategoryId('');
    setStatusFilter('active');
    resetPagination();
  };
  const handlePageChange = (nextPage: number) => {
    if (!Number.isInteger(nextPage) || nextPage < DEFAULT_PAGE) return;
    if (nextPage > effectivePage && !hasNextPage) return;
    setPaging({ scope: scopeKey, page: nextPage });
  };

  const requestStatusChange = (product: Product, nextActive: boolean) => {
    if (!canWriteCatalog || togglingIdsRef.current.has(product.product_id)) {
      return;
    }
    setStatusChangeError(null);
    setPendingStatusChange({ product, nextActive });
  };

  const cancelStatusChange = () => {
    if (
      pendingStatusChange &&
      togglingIdsRef.current.has(pendingStatusChange.product.product_id)
    ) {
      return;
    }
    setPendingStatusChange(null);
    setStatusChangeError(null);
  };

  const confirmStatusChange = async () => {
    if (!pendingStatusChange) return;
    const { product, nextActive } = pendingStatusChange;
    if (!canWriteCatalog || togglingIdsRef.current.has(product.product_id)) {
      return;
    }
    setStatusChangeError(null);
    togglingIdsRef.current.add(product.product_id);
    setTogglingProductIds((prev) =>
      prev.includes(product.product_id) ? prev : [...prev, product.product_id]
    );
    try {
      await patchProductMutation.mutateAsync({
        productId: product.product_id,
        payload: { is_active: nextActive },
      });
      toast.success(
        `${product.name} marked ${nextActive ? 'active' : 'inactive'}`
      );
      setPendingStatusChange(null);
    } catch (error) {
      const message = formatCatalogMutationError(
        error,
        'Unable to update product status.'
      );
      setStatusChangeError({
        title: nextActive
          ? 'Could not restore product'
          : 'Could not deactivate product',
        message,
        supportRef: getServerSupportTraceId(error),
      });
    } finally {
      togglingIdsRef.current.delete(product.product_id);
      setTogglingProductIds((prev) =>
        prev.filter((id) => id !== product.product_id)
      );
    }
  };

  const hasActiveFilters =
    normalizedSearch.length > 0 ||
    selectedCategoryId.length > 0 ||
    statusFilter !== 'active';

  return {
    canWriteCatalog,
    isBranchLocal,
    selectedProductId,
    initialDetailsTab,
    initialDetailsBranchId,
    setSelectedProductId,
    searchTerm,
    selectedCategoryId,
    statusFilter,
    includeInactive,
    hasActiveFilters,
    page: effectivePage,
    pageSize,
    totalCount,
    hasNextPage,
    categories,
    categoryTree,
    categoryNameById,
    getCategoryName,
    products,
    categoriesQuery,
    productsQuery,
    isProductsUpdating,
    categoryModalState,
    setCategoryModalState,
    openCreateCategoryModal: () => {
      if (canWriteCatalog) {
        setCategoryModalState({ open: true, category: null });
      }
    },
    openEditCategoryModal: (category: ProductCategory) => {
      if (canWriteCatalog) setCategoryModalState({ open: true, category });
    },
    closeCategoryModal: () =>
      setCategoryModalState({ open: false, category: null }),
    productModalState,
    setProductModalState,
    openCreateProductModal: () => {
      if (canWriteCatalog) {
        setProductModalState({ mode: 'create', product: null });
      }
    },
    openEditProductModal: (product: Product) => {
      if (canWriteCatalog) {
        setProductModalState({ mode: 'edit', product });
      }
    },
    closeProductModal: () =>
      setProductModalState({ mode: null, product: null }),
    togglingProductIds,
    pendingStatusChange,
    statusChangeError,
    handleSearchChange,
    handleCategoryChange,
    handleCategorySelect,
    handleStatusFilterChange,
    resetFilters,
    handlePageChange,
    requestStatusChange,
    confirmStatusChange,
    cancelStatusChange,
  };
}
