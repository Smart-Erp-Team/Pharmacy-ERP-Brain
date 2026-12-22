import { useRef } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import {
  getStableAttemptKey,
  getStableMapAttemptKey,
  type AttemptKeyRecord,
} from '../../../lib/api/idempotency';
import type {
  CreateProductCategoryRequest,
  CreateProductRequest,
  CreateProductUomRequest,
  UpdateProductCategoryRequest,
  UpdateProductRequest,
  UpdateProductUomRequest,
  UpsertReorderRuleRequest,
} from '../../../types/api';
import {
  createProduct,
  createProductCategory,
  createProductUom,
  patchProduct,
  patchProductCategory,
  patchProductUom,
  upsertReorderRule,
} from '../api/catalogApi';
import { invalidateDashboardOverviewQueries } from '../../../lib/dashboardCache';
import {
  INVENTORY_BALANCES_KEY,
  INVENTORY_SUMMARY_KEY,
} from '../../../lib/inventoryCache';
import { productsKeys } from './productsKeys';

export interface CreateCategoryVariables {
  payload: CreateProductCategoryRequest;
  idempotencyKey?: string;
}

export function useCreateCategoryMutation() {
  const queryClient = useQueryClient();
  const attemptRef = useRef<AttemptKeyRecord | null>(null);

  return useMutation({
    mutationFn: ({ payload, idempotencyKey }: CreateCategoryVariables) =>
      createProductCategory(payload, {
        idempotencyKey: getStableAttemptKey(
          attemptRef,
          JSON.stringify(payload),
          idempotencyKey
        ),
      }),
    onSuccess: async () => {
      attemptRef.current = null;
      await queryClient.invalidateQueries({
        queryKey: productsKeys.categoryLists(),
      });
    },
  });
}

export interface PatchCategoryVariables {
  categoryId: string;
  payload: UpdateProductCategoryRequest;
  idempotencyKey?: string;
}

export function usePatchCategoryMutation() {
  const queryClient = useQueryClient();
  const attemptMapRef = useRef<Map<string, AttemptKeyRecord>>(new Map());

  return useMutation({
    mutationFn: ({
      categoryId,
      payload,
      idempotencyKey,
    }: PatchCategoryVariables) => {
      const entityKey = categoryId.trim();
      return patchProductCategory(categoryId, payload, {
        idempotencyKey: getStableMapAttemptKey(
          attemptMapRef.current,
          entityKey,
          JSON.stringify({ categoryId: entityKey, payload }),
          idempotencyKey
        ),
      });
    },
    onSuccess: async (_category, variables) => {
      const entityKey = variables.categoryId.trim();
      attemptMapRef.current.delete(entityKey);
      await Promise.all([
        queryClient.invalidateQueries({
          queryKey: productsKeys.categoryLists(),
        }),
        queryClient.invalidateQueries({
          queryKey: productsKeys.categoryDetail(entityKey),
        }),
      ]);
    },
  });
}

export interface CreateProductVariables {
  payload: CreateProductRequest;
  idempotencyKey?: string;
}

export function useCreateProductMutation() {
  const queryClient = useQueryClient();
  const attemptRef = useRef<AttemptKeyRecord | null>(null);

  return useMutation({
    mutationFn: ({ payload, idempotencyKey }: CreateProductVariables) =>
      createProduct(payload, {
        idempotencyKey: getStableAttemptKey(
          attemptRef,
          JSON.stringify(payload),
          idempotencyKey
        ),
      }),
    onSuccess: async () => {
      attemptRef.current = null;
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: productsKeys.lists() }),
        queryClient.invalidateQueries({ queryKey: productsKeys.barcodes() }),
        invalidateDashboardOverviewQueries(queryClient),
      ]);
    },
  });
}

export interface PatchProductVariables {
  productId: string;
  payload: UpdateProductRequest;
  idempotencyKey?: string;
}

export function usePatchProductMutation() {
  const queryClient = useQueryClient();
  const attemptMapRef = useRef<Map<string, AttemptKeyRecord>>(new Map());

  return useMutation({
    mutationFn: ({
      productId,
      payload,
      idempotencyKey,
    }: PatchProductVariables) => {
      const entityKey = productId.trim();
      return patchProduct(productId, payload, {
        idempotencyKey: getStableMapAttemptKey(
          attemptMapRef.current,
          entityKey,
          JSON.stringify({ productId: entityKey, payload }),
          idempotencyKey
        ),
      });
    },
    onSuccess: async (_product, variables) => {
      const productId = variables.productId.trim();
      attemptMapRef.current.delete(productId);
      const { payload } = variables;
      const affectsStock = [
        'name',
        'sku',
        'generic_name',
        'barcode',
        'brand_name',
        'base_uom_code',
        'expiry_alert_days',
        'is_active',
      ].some((field) => field in payload);
      await Promise.all([
        payload.base_uom_code !== undefined &&
          queryClient.invalidateQueries({
            queryKey: [...INVENTORY_SUMMARY_KEY, { product_id: productId }],
          }),
        affectsStock &&
          queryClient.invalidateQueries({ queryKey: INVENTORY_BALANCES_KEY }),
        (payload.expiry_alert_days !== undefined ||
          payload.is_active !== undefined) &&
          invalidateDashboardOverviewQueries(queryClient),
        queryClient.invalidateQueries({ queryKey: productsKeys.lists() }),
        queryClient.invalidateQueries({ queryKey: productsKeys.barcodes() }),
        queryClient.invalidateQueries({
          queryKey: productsKeys.detail(productId),
        }),
        queryClient.invalidateQueries({
          queryKey: productsKeys.uoms(productId),
        }),
      ]);
    },
  });
}

export interface CreateProductUomVariables {
  productId: string;
  payload: CreateProductUomRequest;
  idempotencyKey?: string;
}

export function useCreateProductUomMutation() {
  const queryClient = useQueryClient();
  const attemptMapRef = useRef<Map<string, AttemptKeyRecord>>(new Map());

  return useMutation({
    mutationFn: ({
      productId,
      payload,
      idempotencyKey,
    }: CreateProductUomVariables) => {
      const entityKey = productId.trim();
      return createProductUom(productId, payload, {
        idempotencyKey: getStableMapAttemptKey(
          attemptMapRef.current,
          entityKey,
          JSON.stringify({ productId: entityKey, payload }),
          idempotencyKey
        ),
      });
    },
    onSuccess: async (_uom, variables) => {
      const productId = variables.productId.trim();
      attemptMapRef.current.delete(productId);
      await Promise.all([
        queryClient.invalidateQueries({
          queryKey: productsKeys.uoms(productId),
        }),
        queryClient.invalidateQueries({
          queryKey: productsKeys.detail(productId),
        }),
        queryClient.invalidateQueries({ queryKey: productsKeys.lists() }),
        queryClient.invalidateQueries({ queryKey: productsKeys.barcodes() }),
      ]);
    },
  });
}

export interface PatchProductUomVariables {
  productId: string;
  uomId: string;
  payload: UpdateProductUomRequest;
  idempotencyKey?: string;
}

export function usePatchProductUomMutation() {
  const queryClient = useQueryClient();
  const attemptMapRef = useRef<Map<string, AttemptKeyRecord>>(new Map());

  return useMutation({
    mutationFn: ({
      productId,
      uomId,
      payload,
      idempotencyKey,
    }: PatchProductUomVariables) => {
      const normalizedProductId = productId.trim();
      const normalizedUomId = uomId.trim();
      const entityKey = `${normalizedProductId}:${normalizedUomId}`;
      return patchProductUom(productId, uomId, payload, {
        idempotencyKey: getStableMapAttemptKey(
          attemptMapRef.current,
          entityKey,
          JSON.stringify({
            productId: normalizedProductId,
            uomId: normalizedUomId,
            payload,
          }),
          idempotencyKey
        ),
      });
    },
    onSuccess: async (_uom, variables) => {
      const productId = variables.productId.trim();
      attemptMapRef.current.delete(`${productId}:${variables.uomId.trim()}`);
      await Promise.all([
        queryClient.invalidateQueries({
          queryKey: productsKeys.uoms(productId),
        }),
        queryClient.invalidateQueries({
          queryKey: productsKeys.detail(productId),
        }),
        queryClient.invalidateQueries({ queryKey: productsKeys.lists() }),
        queryClient.invalidateQueries({ queryKey: productsKeys.barcodes() }),
      ]);
    },
  });
}

export interface UpsertReorderRuleVariables {
  branchId: string;
  productId: string;
  payload: UpsertReorderRuleRequest;
  idempotencyKey?: string;
}

export type PutReorderRuleVariables = UpsertReorderRuleVariables;

export function useUpsertReorderRuleMutation() {
  const queryClient = useQueryClient();
  const attemptMapRef = useRef<Map<string, AttemptKeyRecord>>(new Map());

  return useMutation({
    mutationFn: ({
      branchId,
      productId,
      payload,
      idempotencyKey,
    }: UpsertReorderRuleVariables) => {
      const normalizedBranchId = branchId.trim();
      const normalizedProductId = productId.trim();
      const entityKey = `${normalizedBranchId}:${normalizedProductId}`;
      return upsertReorderRule(branchId, productId, payload, {
        idempotencyKey: getStableMapAttemptKey(
          attemptMapRef.current,
          entityKey,
          JSON.stringify({
            branchId: normalizedBranchId,
            productId: normalizedProductId,
            payload,
          }),
          idempotencyKey
        ),
      });
    },
    onSuccess: async (_rule, variables) => {
      const normalizedBranchId = variables.branchId.trim();
      const normalizedProductId = variables.productId.trim();
      attemptMapRef.current.delete(
        `${normalizedBranchId}:${normalizedProductId}`
      );
      await Promise.all([
        invalidateDashboardOverviewQueries(queryClient),
        queryClient.invalidateQueries({ queryKey: INVENTORY_BALANCES_KEY }),
        queryClient.invalidateQueries({
          queryKey: productsKeys.reorderRule(
            normalizedBranchId,
            normalizedProductId
          ),
        }),
      ]);
    },
  });
}

export const usePutReorderRuleMutation = useUpsertReorderRuleMutation;
