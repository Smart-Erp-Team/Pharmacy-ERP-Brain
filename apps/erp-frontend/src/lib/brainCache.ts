/**
 * Pharmacy ERP — Shared Brain Query Keys & Cross-Domain Cache Invalidation
 *
 * Normalized TanStack Query key factory (strips `undefined` and blank strings)
 * plus shared proposal-decision cache invalidation coordinating Brain, Catalog
 * reorder rules, Inventory balances/summaries, and Dashboard overview without
 * circular feature imports (`STRUCTURE.md §§1, 2, 5`).
 */

import type { QueryClient } from '@tanstack/react-query';
import type {
  BrainActionOutcome,
  BrainInsightsQueryParams,
  BrainProposalsQueryParams,
  BrainRecommendationsQueryParams,
} from './api/brainSchemas';
import { invalidateDashboardOverviewQueries } from './dashboardCache';
import {
  INVENTORY_BALANCES_KEY,
  INVENTORY_SUMMARY_KEY,
} from './inventoryCache';

export const BRAIN_CACHE_ROOT = ['brain'] as const;

export const PRODUCTS_REORDER_RULES_KEY = ['products', 'reorder-rule'] as const;

function normalizeOptionalString(
  value: string | null | undefined
): string | undefined {
  if (typeof value !== 'string') {
    return undefined;
  }
  const trimmed = value.trim();
  return trimmed.length > 0 ? trimmed : undefined;
}

function normalizeInsightsParams(
  params?: BrainInsightsQueryParams
): Record<string, string> {
  const normalized: Record<string, string> = {};
  if (params?.entity_type) {
    normalized.entity_type = params.entity_type;
  }
  const entityId = normalizeOptionalString(params?.entity_id);
  if (entityId) {
    normalized.entity_id = entityId;
  }
  if (params?.severity) {
    normalized.severity = params.severity;
  }
  const branchId = normalizeOptionalString(params?.branch_id);
  if (branchId) {
    normalized.branch_id = branchId;
  }
  return normalized;
}

function normalizeRecommendationsParams(
  params?: BrainRecommendationsQueryParams
): Record<string, string | number> {
  const normalized: Record<string, string | number> = {};
  if (params?.status) {
    normalized.status = params.status;
  }
  const productId = normalizeOptionalString(params?.product_id);
  if (productId) {
    normalized.product_id = productId;
  }
  const branchId = normalizeOptionalString(params?.branch_id);
  if (branchId) {
    normalized.branch_id = branchId;
  }
  if (
    typeof params?.limit === 'number' &&
    Number.isInteger(params.limit) &&
    params.limit > 0
  ) {
    normalized.limit = params.limit;
  }
  return normalized;
}

function normalizeProposalsParams(
  params?: BrainProposalsQueryParams
): Record<string, string | number> {
  const normalized: Record<string, string | number> = {};
  if (params?.status) {
    normalized.status = params.status;
  }
  if (
    typeof params?.limit === 'number' &&
    Number.isInteger(params.limit) &&
    params.limit > 0
  ) {
    normalized.limit = params.limit;
  }
  return normalized;
}

export const brainKeys = {
  all: BRAIN_CACHE_ROOT,
  health: () => [...BRAIN_CACHE_ROOT, 'health'] as const,
  jobs: () => [...BRAIN_CACHE_ROOT, 'jobs'] as const,
  forecasts: () => [...BRAIN_CACHE_ROOT, 'forecasts'] as const,
  forecast: (productId: string, branchId: string) =>
    [
      ...BRAIN_CACHE_ROOT,
      'forecasts',
      productId.trim(),
      branchId.trim(),
    ] as const,
  insights: () => [...BRAIN_CACHE_ROOT, 'insights'] as const,
  insightList: (params?: BrainInsightsQueryParams) =>
    [...BRAIN_CACHE_ROOT, 'insights', normalizeInsightsParams(params)] as const,
  recommendations: () => [...BRAIN_CACHE_ROOT, 'recommendations'] as const,
  recommendationList: (params?: BrainRecommendationsQueryParams) =>
    [
      ...BRAIN_CACHE_ROOT,
      'recommendations',
      normalizeRecommendationsParams(params),
    ] as const,
  proposals: () => [...BRAIN_CACHE_ROOT, 'proposals'] as const,
  proposalList: (params?: BrainProposalsQueryParams) =>
    [
      ...BRAIN_CACHE_ROOT,
      'proposals',
      normalizeProposalsParams(params),
    ] as const,
  proposalDetail: (proposalId: string) =>
    [...BRAIN_CACHE_ROOT, 'proposals', 'detail', proposalId.trim()] as const,
};

export interface InvalidateAfterProposalDecisionParams {
  readonly branchId?: string | null;
  readonly productId?: string | null;
  readonly outcome?: BrainActionOutcome;
}

/**
 * Invalidates Brain caches and affected ERP reorder-rule, inventory, and
 * dashboard queries after a proposal approval/decision completes (or returns
 * an uncertain outcome where ERP may already have persisted the change).
 */
export async function invalidateAfterProposalDecision(
  queryClient: QueryClient,
  params: InvalidateAfterProposalDecisionParams = {}
): Promise<void> {
  const branchId = normalizeOptionalString(params.branchId);
  const productId = normalizeOptionalString(params.productId);

  const tasks: Array<Promise<void>> = [
    queryClient.invalidateQueries({ queryKey: brainKeys.proposals() }),
    queryClient.invalidateQueries({ queryKey: brainKeys.insights() }),
    queryClient.invalidateQueries({ queryKey: brainKeys.recommendations() }),
  ];

  if (params.outcome !== 'failed') {
    const reorderRuleKey =
      branchId && productId
        ? ([...PRODUCTS_REORDER_RULES_KEY, branchId, productId] as const)
        : PRODUCTS_REORDER_RULES_KEY;

    tasks.push(
      queryClient.invalidateQueries({ queryKey: reorderRuleKey }),
      queryClient.invalidateQueries({ queryKey: INVENTORY_BALANCES_KEY }),
      queryClient.invalidateQueries({ queryKey: INVENTORY_SUMMARY_KEY }),
      invalidateDashboardOverviewQueries(queryClient)
    );
  }

  await Promise.all(tasks);
}
