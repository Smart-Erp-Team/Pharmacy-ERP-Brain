import { isPlainRecord } from '../../../lib/api/normalizers';
import { useLocation, useSearchParams } from 'react-router-dom';
import {
  type ErrorFeedback,
  errorFeedback,
  formatApiErrorMessage,
  getServerSupportTraceId,
} from '../../../lib/api/errorFormatting';
import { useEffect, useId, useMemo, useRef, useState } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { useForm } from 'react-hook-form';
import { toast } from '../../../lib/toast';
import { useAuth } from '../../../hooks/useAuth';
import { canWriteCatalog as checkCanWriteCatalog } from '../../../lib/auth/permissions';
import { useDebouncedValue } from '../../../hooks/useDebouncedValue';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import {
  hasNextNumberedPage,
  DEFAULT_PAGE,
  DEFAULT_PAGE_SIZE,
} from '../../../lib/api/pagination';
import type { Product, ProductCategory } from '../../../types/api';
import {
  applyCategoryFormApiError,
  applyCreateProductFormApiError,
  applyEditProductFormApiError,
} from '../schemas/catalogErrorMapper';
import {
  buildCategoryTree,
  categoryDtoToFormValues,
  createCategoryFormSchema,
  DEFAULT_CATEGORY_FORM_VALUES,
  getEligibleParentCategories,
  toCategoryCreatePayload,
  toCategoryPatchPayload,
  type CategoryFormValues,
  type CategoryTreeNode,
} from '../schemas/categorySchema';
import {
  createProductFormSchema,
  DEFAULT_CREATE_PRODUCT_FORM_VALUES,
  editProductFormSchema,
  productDtoToEditFormValues,
  readProductLink,
  toCreateProductPayload,
  toProductPatchPayload,
  type CreateProductFormValues,
  type EditProductFormValues,
} from '../schemas/productSchema';
import {
  useCreateCategoryMutation,
  useCreateProductMutation,
  usePatchCategoryMutation,
  usePatchProductMutation,
} from './useCatalogMutations';
import {
  useAllProductCategoriesQuery,
  useProductsQuery,
} from './useCatalogQueries';

export const PRODUCTS_PAGE_SIZE = DEFAULT_PAGE_SIZE;

export const EDIT_PRODUCT_TEXT_FIELDS = [
  {
    name: 'name',
    label: 'Product name',
    placeholder: 'Panadol 500mg Tablets',
    maxLength: 180,
    type: 'text',
  },
  {
    name: 'barcode',
    label: 'Barcode (optional)',
    placeholder: '6221048001234',
    maxLength: 80,
    type: 'text',
  },
  {
    name: 'generic_name',
    label: 'Generic name (optional)',
    placeholder: 'Paracetamol 500mg',
    maxLength: 180,
    type: 'text',
  },
  {
    name: 'brand_name',
    label: 'Brand name (optional)',
    placeholder: 'Panadol',
    maxLength: 180,
    type: 'text',
  },
  {
    name: 'image_url',
    label: 'Product image URL (optional)',
    placeholder: 'https://cdn.pharmaplus.eg/products/item.jpg',
    maxLength: 300,
    type: 'url',
  },
  {
    name: 'tax_percent',
    label: 'Tax rate (%)',
    placeholder: '14',
    type: 'text',
    inputMode: 'decimal' as const,
    hint: 'Percentage 0–100 (stored as 0–1 decimal, e.g. 14 → 0.14)',
  },
  {
    name: 'expiry_alert_days',
    label: 'Expiry alert days',
    placeholder: '30',
    type: 'text',
    inputMode: 'numeric' as const,
    hint: 'Whole days between 0 and 3650',
  },
] as const;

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

export function useProductsPageState(
  options: UseProductsPageStateOptions = {}
) {
  const pageSize = options.pageSize ?? PRODUCTS_PAGE_SIZE;
  const { runtime, currentUser, activeNode } = useAuth();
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
  function setSelectedProductId(id: string | null) {
    const next = new URLSearchParams(params);
    if (id === null) next.delete('productId');
    else next.set('productId', id);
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
                includeInactive,
                page: effectivePage,
              },
            },
    });
  }
  // Restore the list after reloading a detail entry without putting search terms in shared links.
  const entry: unknown = useLocation().state;
  const catalog =
    selectedProductId &&
    currentUser &&
    isPlainRecord(entry) &&
    isPlainRecord(entry.catalog) &&
    entry.catalog.scope === scope
      ? entry.catalog
      : undefined;
  const [searchTerm, setSearchTerm] = useState(
    typeof catalog?.searchTerm === 'string' ? catalog.searchTerm : ''
  );
  const [selectedCategoryId, setSelectedCategoryId] = useState(
    typeof catalog?.selectedCategoryId === 'string'
      ? catalog.selectedCategoryId
      : ''
  );
  const [includeInactive, setIncludeInactive] = useState(
    catalog?.includeInactive === true
  );

  const normalizedSearch = searchTerm.trim();
  const debouncedSearch = useDebouncedValue(normalizedSearch);
  const scopeKey = `${debouncedSearch}|${selectedCategoryId}|${String(includeInactive)}`;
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

  // Reset stored page whenever the filter scope changes so clearing back to a
  // prior filter never restores a stale page > 1 (without render-phase setState).
  useEffect(() => {
    return () => {
      setPaging((current) =>
        current.page === DEFAULT_PAGE
          ? current
          : { scope: '', page: DEFAULT_PAGE }
      );
    };
  }, [scopeKey]);

  const [categoryModalEntry, setCategoryModalEntry] = useState<
    CategoryModalState & { scope: string }
  >({
    open: false,
    category: null,
    scope: '',
  });
  const [productModalEntry, setProductModalEntry] = useState<
    ProductModalState & { scope: string }
  >({
    mode: null,
    product: null,
    scope: '',
  });
  const [togglingProductIds, setTogglingProductIds] = useState<string[]>([]);
  const togglingIdsRef = useRef<Set<string>>(new Set());

  // Browser navigation can change the active product without unmounting this page.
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
  const categoriesQuery = useAllProductCategoriesQuery(
    { include_inactive: true },
    { enabled: selectedProductId !== '' }
  );

  const productsQuery = useProductsQuery(
    {
      page: effectivePage,
      page_size: pageSize,
      search: debouncedSearch || undefined,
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

  const products = useMemo(
    () => productsQuery.data?.items ?? [],
    [productsQuery.data?.items]
  );
  const totalCount = productsQuery.data ? productsQuery.data.total_count : null;
  const hasNextPage = hasNextNumberedPage(productsQuery.data);

  const categoryTree: readonly CategoryTreeNode[] = useMemo(
    () => buildCategoryTree(categories, { includeInactive }),
    [categories, includeInactive]
  );

  const categoryNameById: ReadonlyMap<string, string> = useMemo(() => {
    const map = new Map<string, string>();
    if (categoriesQuery.isError) {
      return map;
    }
    for (const category of categories) {
      map.set(category.category_id, category.name);
    }
    return map;
  }, [categories, categoriesQuery.isError]);

  const getCategoryName = (categoryId: string): string => {
    if (categoriesQuery.isError) {
      return 'Category unavailable';
    }
    if (categoriesQuery.isPending) {
      return 'Loading category...';
    }
    return categoryNameById.get(categoryId) ?? 'Category unavailable';
  };

  const resetPagination = () => {
    setPaging((prev) =>
      prev.page === DEFAULT_PAGE ? prev : { ...prev, page: DEFAULT_PAGE }
    );
  };

  const handleSearchChange = (nextSearch: string) => {
    setSearchTerm(nextSearch);
  };

  const handleCategoryChange = (nextCategoryId: string) => {
    setSelectedCategoryId(nextCategoryId);
    resetPagination();
  };

  const handleCategorySelect = (categoryId: string) => {
    const nextId = selectedCategoryId === categoryId ? '' : categoryId;
    handleCategoryChange(nextId);
  };

  const handleIncludeInactiveChange = (nextIncludeInactive: boolean) => {
    setIncludeInactive(nextIncludeInactive);
    if (!nextIncludeInactive && selectedCategoryId) {
      const selected = categories.find(
        (item) => item.category_id === selectedCategoryId
      );
      if (selected && !selected.is_active) {
        setSelectedCategoryId('');
      }
    }
    resetPagination();
  };

  const resetFilters = () => {
    setSearchTerm('');
    setSelectedCategoryId('');
    setIncludeInactive(false);
    resetPagination();
  };

  const handlePageChange = (nextPage: number) => {
    if (!Number.isInteger(nextPage) || nextPage < DEFAULT_PAGE) {
      return;
    }
    if (nextPage > effectivePage && !hasNextPage) {
      return;
    }
    setPaging({ scope: scopeKey, page: nextPage });
  };

  const openCreateCategoryModal = () => {
    if (!canWriteCatalog) {
      return;
    }
    setCategoryModalState({ open: true, category: null });
  };

  const openEditCategoryModal = (category: ProductCategory) => {
    if (!canWriteCatalog) {
      return;
    }
    setCategoryModalState({ open: true, category });
  };

  const closeCategoryModal = () => {
    setCategoryModalState({ open: false, category: null });
  };

  const openCreateProductModal = () => {
    if (!canWriteCatalog) {
      return;
    }
    setProductModalState({ mode: 'create', product: null });
  };

  const openEditProductModal = (product: Product) => {
    if (!canWriteCatalog) {
      return;
    }
    setProductModalState({ mode: 'edit', product });
  };

  const closeProductModal = () => {
    setProductModalState({ mode: null, product: null });
  };

  const handleToggleActive = async (product: Product, nextActive: boolean) => {
    if (!canWriteCatalog || togglingIdsRef.current.has(product.product_id)) {
      return;
    }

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
    } catch (error) {
      const message = formatApiErrorMessage(
        error,
        'Unable to update product status.'
      );
      toast.error(message, { supportRef: getServerSupportTraceId(error) });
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
    includeInactive;

  return {
    canWriteCatalog,
    isBranchLocal,
    selectedProductId,
    setSelectedProductId,
    searchTerm,
    selectedCategoryId,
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
    openCreateCategoryModal,
    openEditCategoryModal,
    closeCategoryModal,
    productModalState,
    setProductModalState,
    openCreateProductModal,
    openEditProductModal,
    closeProductModal,
    togglingProductIds,
    handleSearchChange,
    handleCategoryChange,
    handleCategorySelect,
    handleIncludeInactiveChange,
    resetFilters,
    handlePageChange,
    handleToggleActive,
  };
}

export function buildEligibleParentOptions(
  editingCategoryId: string | null | undefined,
  categories: readonly ProductCategory[],
  currentParentId?: string | null
) {
  const eligible = getEligibleParentCategories(editingCategoryId, categories);
  const options = [
    { value: '', label: 'No parent category' },
    ...eligible.map((item) => ({
      value: item.category_id,
      label: item.is_active
        ? `${item.name} (${item.code})`
        : `${item.name} (${item.code}) — Inactive`,
    })),
  ];

  if (
    currentParentId &&
    !categories.some((item) => item.category_id === currentParentId)
  ) {
    options.push({
      value: currentParentId,
      label: 'Current parent category',
    });
  }

  return options;
}

export interface ProductCategoryOptionsConfig {
  includeInactive?: boolean;
  emptyLabel: string;
  currentCategoryId?: string;
}

export function buildProductCategoryOptions(
  categories: readonly ProductCategory[],
  {
    includeInactive = false,
    emptyLabel,
    currentCategoryId,
  }: ProductCategoryOptionsConfig
) {
  const visible = categories
    .filter(
      (category) =>
        includeInactive ||
        category.is_active ||
        (currentCategoryId !== undefined &&
          category.category_id === currentCategoryId)
    )
    .slice()
    .sort((a, b) => a.name.localeCompare(b.name));

  const options = [
    { value: '', label: emptyLabel },
    ...visible.map((category) => ({
      value: category.category_id,
      label: category.is_active ? category.name : `${category.name} (Inactive)`,
    })),
  ];

  if (
    currentCategoryId &&
    !options.some((option) => option.value === currentCategoryId)
  ) {
    options.push({
      value: currentCategoryId,
      label: 'Category unavailable',
    });
  }

  return options;
}

export function useCategoryForm({
  category,
  categories,
  onClose,
}: {
  category: ProductCategory | null;
  categories: readonly ProductCategory[];
  onClose: () => void;
}) {
  const isEdit = category !== null;
  const formId = useId();
  const createMutation = useCreateCategoryMutation();
  const patchMutation = usePatchCategoryMutation();
  const isPending = createMutation.isPending || patchMutation.isPending;
  const [submitError, setSubmitError] = useState<ErrorFeedback | null>(null);

  const schema = useMemo(
    () => createCategoryFormSchema(category?.category_id ?? null, categories),
    [category?.category_id, categories]
  );

  const parentOptions = useMemo(
    () =>
      buildEligibleParentOptions(
        category?.category_id ?? null,
        categories,
        category?.parent_category_id
      ),
    [categories, category?.category_id, category?.parent_category_id]
  );

  const rawDefaults = category
    ? categoryDtoToFormValues(category)
    : DEFAULT_CATEGORY_FORM_VALUES;
  const defaultValues: CategoryFormValues =
    rawDefaults.parent_category_id &&
    !parentOptions.some((opt) => opt.value === rawDefaults.parent_category_id)
      ? { ...rawDefaults, parent_category_id: '' }
      : rawDefaults;

  const {
    register,
    control,
    handleSubmit,
    setError,
    formState: { errors, isDirty },
  } = useForm<CategoryFormValues>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues,
  });

  const handleClose = () => {
    if (!isPending) onClose();
  };

  const handleFormSubmit = handleSubmit(async (values) => {
    if (isPending || (isEdit && !isDirty)) return;
    setSubmitError(null);
    try {
      if (category) {
        await patchMutation.mutateAsync({
          categoryId: category.category_id,
          payload: toCategoryPatchPayload(values),
        });
        toast.success(`Category "${values.name.trim()}" updated`);
      } else {
        await createMutation.mutateAsync({
          payload: toCategoryCreatePayload(values),
        });
        toast.success(`Category "${values.name.trim()}" created`);
      }
      onClose();
    } catch (error) {
      const formError = applyCategoryFormApiError(error, setError);
      if (formError) {
        setSubmitError(errorFeedback(error, formError));
      }
    }
  });

  return {
    isEdit,
    formId,
    isPending,
    submitError,
    parentOptions,
    register,
    control,
    errors,
    isDirty,
    handleClose,
    handleFormSubmit,
  };
}

export function useCreateProductForm({ onClose }: { onClose: () => void }) {
  const formId = useId();
  const createMutation = useCreateProductMutation();
  const isPending = createMutation.isPending;
  const [submitError, setSubmitError] = useState<ErrorFeedback | null>(null);

  const {
    register,
    control,
    handleSubmit,
    setError,
    setValue,
    getValues,
    clearErrors,
    reset,
    formState: { errors },
  } = useForm<CreateProductFormValues>({
    resolver: zodResolver(createProductFormSchema),
    mode: 'onTouched',
    defaultValues: DEFAULT_CREATE_PRODUCT_FORM_VALUES,
  });

  const handleClose = () => {
    if (isPending) return;
    reset(DEFAULT_CREATE_PRODUCT_FORM_VALUES);
    setSubmitError(null);
    onClose();
  };

  const handleSellableForUnit = (
    uomKey: 'base_uom' | 'strip_uom' | 'box_uom',
    nextSellable: boolean
  ) => {
    setValue(`${uomKey}.is_sellable`, nextSellable, {
      shouldDirty: true,
      shouldValidate: true,
    });
    if (!nextSellable) {
      setValue(`${uomKey}.sale_unit_price`, '', { shouldDirty: true });
      clearErrors(`${uomKey}.sale_unit_price`);
    }
  };

  const handleSellableChange = (nextSellable: boolean) => {
    handleSellableForUnit('base_uom', nextSellable);
  };

  const handleSubUnitSellableChange = (
    uomKey: 'strip_uom' | 'box_uom',
    nextSellable: boolean
  ) => {
    handleSellableForUnit(uomKey, nextSellable);
  };

  const handleSubUnitsToggle = (nextSoldInSubUnits: boolean) => {
    setValue('sold_in_sub_units', nextSoldInSubUnits, {
      shouldDirty: true,
      shouldValidate: false,
    });
    const currentCode = getValues('base_uom.uom_code').trim();
    const currentDisplayName = getValues('base_uom.display_name').trim();

    if (nextSoldInSubUnits) {
      if (currentCode === '' || currentCode.toUpperCase() === 'BOX') {
        setValue('base_uom.uom_code', 'TAB', { shouldDirty: true });
        if (
          currentDisplayName === '' ||
          currentDisplayName.toLowerCase() === 'box'
        ) {
          setValue('base_uom.display_name', 'Tablet', { shouldDirty: true });
        }
      }
      return;
    }

    if (currentCode === '' || currentCode.toUpperCase() === 'TAB') {
      setValue('base_uom.uom_code', 'BOX', { shouldDirty: true });
      if (
        currentDisplayName === '' ||
        currentDisplayName.toLowerCase() === 'tablet'
      ) {
        setValue('base_uom.display_name', 'Box', { shouldDirty: true });
      }
    }
    clearErrors(['strip_uom', 'box_uom']);
  };

  const handleIncludeStripToggle = (nextIncludeStrip: boolean) => {
    setValue('include_strip', nextIncludeStrip, {
      shouldDirty: true,
      shouldValidate: false,
    });
    if (!nextIncludeStrip) {
      clearErrors('strip_uom');
    }
  };

  const handleFormSubmit = handleSubmit(async (values) => {
    if (isPending) return;
    setSubmitError(null);
    try {
      await createMutation.mutateAsync({
        payload: toCreateProductPayload(values),
      });
      toast.success(`Product "${values.name.trim()}" created`);
      reset(DEFAULT_CREATE_PRODUCT_FORM_VALUES);
      onClose();
    } catch (error) {
      const formError = applyCreateProductFormApiError(error, setError, {
        includeStrip: values.sold_in_sub_units && values.include_strip,
      });
      if (formError) {
        setSubmitError(errorFeedback(error, formError));
      }
    }
  });

  return {
    formId,
    isPending,
    submitError,
    register,
    control,
    errors,
    handleClose,
    handleSellableChange,
    handleSubUnitSellableChange,
    handleSubUnitsToggle,
    handleIncludeStripToggle,
    handleFormSubmit,
  };
}

export function useEditProductForm({
  product,
  onClose,
}: {
  product: Product;
  onClose: () => void;
}) {
  const formId = useId();
  const patchMutation = usePatchProductMutation();
  const isPending = patchMutation.isPending;
  const [submitError, setSubmitError] = useState<ErrorFeedback | null>(null);

  const {
    register,
    control,
    handleSubmit,
    setError,
    formState: { errors, isDirty },
  } = useForm<EditProductFormValues>({
    resolver: zodResolver(editProductFormSchema),
    mode: 'onTouched',
    defaultValues: productDtoToEditFormValues(product),
  });

  const handleClose = () => {
    if (!isPending) onClose();
  };

  const handleFormSubmit = handleSubmit(async (values) => {
    if (isPending || !isDirty) return;
    setSubmitError(null);
    try {
      await patchMutation.mutateAsync({
        productId: product.product_id,
        payload: toProductPatchPayload(values),
      });
      toast.success(`Product "${values.name.trim()}" updated`);
      onClose();
    } catch (error) {
      const formError = applyEditProductFormApiError(error, setError);
      if (formError) {
        setSubmitError(errorFeedback(error, formError));
      }
    }
  });

  return {
    formId,
    isPending,
    submitError,
    register,
    control,
    errors,
    isDirty,
    handleClose,
    handleFormSubmit,
  };
}
