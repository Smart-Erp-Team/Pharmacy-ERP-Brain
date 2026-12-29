/**
 * Pharmacy ERP — Acyclic Read-Only Catalog & Reorder Rule Lookups
 *
 * Thin TanStack Query lookup hooks calling existing ERP catalog endpoints
 * with exact `['products', ...]` cache keys so `features/ai` shares ERP's
 * query cache with ZERO imports from `features/products` (`STRUCTURE.md §5`).
 */

import { useQuery, type UseQueryResult } from '@tanstack/react-query';
import type { PagedResult, Product, ReorderRule } from '../../types/api';
import {
  normalizeProduct,
  normalizeReorderRule,
} from './catalogInventoryNormalizers';
import {
  ApiClientError,
  apiClient,
  normalizeContractResponse,
  toInvalidResponseError,
} from './client';
import { ContractValidationError } from './normalizers';
import { buildPaginationQueryParams, parsePagedResult } from './pagination';

export interface CatalogLookupQueryOptions {
  readonly enabled?: boolean;
}

export interface CatalogProductsPageLookupParams {
  readonly page?: number;
  readonly page_size?: number;
  readonly category_id?: string;
  readonly include_inactive?: boolean;
  readonly search?: string;
}

async function fetchProductLookup(
  productId: string,
  signal?: AbortSignal
): Promise<Product> {
  const normalizedId = productId.trim();
  const endpoint = `/products/${encodeURIComponent(normalizedId)}`;
  const { data, status } = await apiClient.get<unknown>(endpoint, { signal });
  const product = normalizeContractResponse(
    normalizeProduct,
    data,
    endpoint,
    status
  );
  if (product.product_id !== normalizedId) {
    throw toInvalidResponseError(
      new ContractValidationError(
        'Product response does not match the requested ID.',
        endpoint
      ),
      status
    );
  }
  return product;
}

async function fetchProductsPageLookup(
  params: CatalogProductsPageLookupParams = {},
  signal?: AbortSignal
): Promise<PagedResult<Product>> {
  const endpoint = '/products';
  const categoryId = params.category_id?.trim();
  const search = params.search?.trim();

  const queryParams: CatalogProductsPageLookupParams = {
    ...buildPaginationQueryParams({
      page: params.page,
      page_size: params.page_size,
    }),
    ...(categoryId ? { category_id: categoryId } : {}),
    ...(params.include_inactive !== undefined
      ? { include_inactive: params.include_inactive }
      : {}),
    ...(search ? { search } : {}),
  };

  const { data } = await apiClient.get<unknown>(endpoint, {
    params: queryParams,
    signal,
  });

  return parsePagedResult<Product>(data, endpoint, (item) =>
    normalizeProduct(item, endpoint)
  );
}

async function fetchReorderRuleLookup(
  branchId: string,
  productId: string,
  signal?: AbortSignal
): Promise<ReorderRule | null> {
  const normalizedBranchId = branchId.trim();
  const normalizedProductId = productId.trim();
  const endpoint = `/branches/${encodeURIComponent(normalizedBranchId)}/products/${encodeURIComponent(normalizedProductId)}/reorder-rule`;

  try {
    const { data, status } = await apiClient.get<unknown>(endpoint, { signal });
    const rule = normalizeContractResponse(
      normalizeReorderRule,
      data,
      endpoint,
      status
    );
    if (
      rule.branch_id !== normalizedBranchId ||
      rule.product_id !== normalizedProductId
    ) {
      throw toInvalidResponseError(
        new ContractValidationError(
          'Reorder rule response does not match requested branch or product ID.',
          endpoint
        ),
        status
      );
    }
    return rule;
  } catch (error: unknown) {
    if (
      error instanceof ApiClientError &&
      error.code === 'NOT_FOUND' &&
      (error.status === undefined || error.status === 404)
    ) {
      return null;
    }
    throw error;
  }
}

export function useProductLookupQuery(
  productId: string | null | undefined,
  options: CatalogLookupQueryOptions = {}
): UseQueryResult<Product> {
  const normalizedId = productId?.trim() ?? '';

  return useQuery({
    queryKey: ['products', 'detail', normalizedId] as const,
    queryFn: ({ signal }) => fetchProductLookup(normalizedId, signal),
    enabled: normalizedId.length > 0 && (options.enabled ?? true),
  });
}

export function useProductsPageLookupQuery(
  params: CatalogProductsPageLookupParams = {},
  options: CatalogLookupQueryOptions = {}
): UseQueryResult<PagedResult<Product>> {
  return useQuery({
    queryKey: ['products', 'list', params] as const,
    queryFn: ({ signal }) => fetchProductsPageLookup(params, signal),
    enabled: options.enabled ?? true,
  });
}

export function useReorderRuleLookupQuery(
  branchId: string | null | undefined,
  productId: string | null | undefined,
  options: CatalogLookupQueryOptions = {}
): UseQueryResult<ReorderRule | null> {
  const normalizedBranchId = branchId?.trim() ?? '';
  const normalizedProductId = productId?.trim() ?? '';

  return useQuery({
    queryKey: [
      'products',
      'reorder-rule',
      normalizedBranchId,
      normalizedProductId,
    ] as const,
    queryFn: ({ signal }) =>
      fetchReorderRuleLookup(normalizedBranchId, normalizedProductId, signal),
    enabled:
      normalizedBranchId.length > 0 &&
      normalizedProductId.length > 0 &&
      (options.enabled ?? true),
  });
}
