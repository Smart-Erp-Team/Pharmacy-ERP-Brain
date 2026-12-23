import { useCallback, useState } from 'react';
import {
  keepPreviousData,
  useQuery,
  useQueryClient,
} from '@tanstack/react-query';
import { fetchAllPages } from '../../../lib/api/pagination';
import type {
  NormalizedResolvedBarcode,
  ProductUom,
  ResolveBarcodeQueryParams,
} from '../../../types/api';
import {
  getProduct,
  getReorderRule,
  listProductCategories,
  listProducts,
  listProductUoms,
  resolveBarcode,
  type ListProductCategoriesParams,
  type ListProductsParams,
  type ListProductUomsParams,
} from '../api/catalogApi';
import {
  productsKeys,
  type AllProductCategoriesKeyParams,
  type AllProductsKeyParams,
} from './productsKeys';

export interface UseCatalogQueryOptions {
  enabled?: boolean;
}

export function useProductCategoriesQuery(
  params: ListProductCategoriesParams = {},
  options: UseCatalogQueryOptions = {}
) {
  return useQuery({
    queryKey: productsKeys.categoryList(params),
    queryFn: () => listProductCategories(params),
    enabled: options.enabled ?? true,
  });
}

export function useAllProductCategoriesQuery(
  params: AllProductCategoriesKeyParams = {},
  options: UseCatalogQueryOptions = {}
) {
  return useQuery({
    queryKey: productsKeys.allCategoryList(params),
    queryFn: () =>
      fetchAllPages((page, pageSize) =>
        listProductCategories({ ...params, page, page_size: pageSize })
      ),
    enabled: options.enabled ?? true,
  });
}

export function useProductsQuery(
  params: ListProductsParams = {},
  options: UseCatalogQueryOptions = {}
) {
  return useQuery({
    queryKey: productsKeys.list(params),
    queryFn: () => listProducts(params),
    placeholderData: keepPreviousData,
    enabled: options.enabled ?? true,
  });
}

export function useAllProductsQuery(
  params: AllProductsKeyParams = {},
  options: UseCatalogQueryOptions = {}
) {
  return useQuery({
    queryKey: productsKeys.allList(params),
    queryFn: () =>
      fetchAllPages((page, pageSize) =>
        listProducts({ ...params, page, page_size: pageSize })
      ),
    enabled: options.enabled ?? true,
  });
}

export function useProductQuery(
  productId: string | undefined,
  options: UseCatalogQueryOptions = {}
) {
  const normalizedProductId = productId?.trim() ?? '';

  return useQuery({
    queryKey: productsKeys.detail(normalizedProductId),
    queryFn: () => {
      if (!normalizedProductId) {
        return Promise.reject(new Error('Product ID is required.'));
      }
      return getProduct(normalizedProductId);
    },
    enabled: normalizedProductId.length > 0 && (options.enabled ?? true),
  });
}

export function useProductUomsQuery(
  productId: string | undefined,
  paramsOrOptions: ListProductUomsParams & UseCatalogQueryOptions = {},
  options?: UseCatalogQueryOptions
) {
  const normalizedProductId = productId?.trim() ?? '';
  const uomParams: ListProductUomsParams | undefined =
    paramsOrOptions.include_inactive !== undefined
      ? { include_inactive: paramsOrOptions.include_inactive }
      : undefined;
  const enabled = options?.enabled ?? paramsOrOptions.enabled ?? true;

  return useQuery({
    queryKey: productsKeys.uoms(normalizedProductId, uomParams),
    queryFn: () => {
      if (!normalizedProductId) {
        return Promise.reject(new Error('Product ID is required.'));
      }
      return listProductUoms(normalizedProductId, uomParams);
    },
    enabled: normalizedProductId.length > 0 && enabled,
  });
}

export function useReorderRuleQuery(
  branchId: string | undefined,
  productId: string | undefined,
  options: UseCatalogQueryOptions = {}
) {
  const normalizedBranchId = branchId?.trim() ?? '';
  const normalizedProductId = productId?.trim() ?? '';

  return useQuery({
    queryKey: productsKeys.reorderRule(normalizedBranchId, normalizedProductId),
    queryFn: () => {
      if (!normalizedBranchId || !normalizedProductId) {
        return Promise.reject(
          new Error('Branch ID and Product ID are required.')
        );
      }
      return getReorderRule(normalizedBranchId, normalizedProductId);
    },
    enabled:
      normalizedBranchId.length > 0 &&
      normalizedProductId.length > 0 &&
      (options.enabled ?? true),
  });
}

function normalizeResolveBarcodeParams(
  params: ResolveBarcodeQueryParams
): ResolveBarcodeQueryParams {
  const code = params.code.trim();
  const branchId = params.branch_id?.trim();
  return {
    code,
    ...(branchId ? { branch_id: branchId } : {}),
  };
}

export function useResolveBarcodeQuery(
  params: ResolveBarcodeQueryParams | null,
  options: UseCatalogQueryOptions = {}
) {
  const normalizedCode = params?.code.trim() ?? '';
  const queryParams: ResolveBarcodeQueryParams = params
    ? normalizeResolveBarcodeParams(params)
    : { code: '' };

  return useQuery({
    queryKey: productsKeys.barcode(queryParams),
    queryFn: () => {
      if (!normalizedCode) {
        return Promise.reject(new Error('Barcode code is required.'));
      }
      return resolveBarcode(queryParams);
    },
    enabled: normalizedCode.length > 0 && (options.enabled ?? true),
  });
}

export interface UseProductUomsLookupResult {
  readonly fetchUoms: (
    productId: string,
    params?: ListProductUomsParams
  ) => Promise<ProductUom[]>;
  readonly isLoading: boolean;
}

export function useProductUomsLookup(): UseProductUomsLookupResult {
  const queryClient = useQueryClient();
  const [pendingCount, setPendingCount] = useState(0);

  const fetchUoms = useCallback(
    async (
      productId: string,
      params: ListProductUomsParams = { include_inactive: false }
    ): Promise<ProductUom[]> => {
      const normalizedProductId = productId.trim();
      if (!normalizedProductId) {
        return Promise.reject(new Error('Product ID is required.'));
      }
      setPendingCount((count) => count + 1);
      try {
        return await queryClient.fetchQuery({
          queryKey: productsKeys.uoms(normalizedProductId, params),
          queryFn: () => listProductUoms(normalizedProductId, params),
        });
      } finally {
        setPendingCount((count) => Math.max(0, count - 1));
      }
    },
    [queryClient]
  );

  return {
    fetchUoms,
    isLoading: pendingCount > 0,
  };
}

export interface UseResolveBarcodeLookupResult {
  readonly resolve: (
    params: ResolveBarcodeQueryParams
  ) => Promise<NormalizedResolvedBarcode>;
  readonly isResolving: boolean;
}

export function useResolveBarcodeLookup(): UseResolveBarcodeLookupResult {
  const queryClient = useQueryClient();
  const [pendingCount, setPendingCount] = useState(0);

  const resolve = useCallback(
    async (
      params: ResolveBarcodeQueryParams
    ): Promise<NormalizedResolvedBarcode> => {
      const queryParams = normalizeResolveBarcodeParams(params);
      if (!queryParams.code) {
        return Promise.reject(new Error('Barcode code is required.'));
      }
      setPendingCount((count) => count + 1);
      try {
        return await queryClient.fetchQuery({
          queryKey: productsKeys.barcode(queryParams),
          queryFn: () => resolveBarcode(queryParams),
        });
      } finally {
        setPendingCount((count) => Math.max(0, count - 1));
      }
    },
    [queryClient]
  );

  return {
    resolve,
    isResolving: pendingCount > 0,
  };
}
