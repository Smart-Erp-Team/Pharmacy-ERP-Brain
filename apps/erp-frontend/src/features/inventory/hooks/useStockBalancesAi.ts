import { useMemo, useState } from 'react';
import type {
  BrainInsight,
  BrainInsightSeverity,
  BrainUpsertReorderRuleRecommendation,
} from '../../../lib/api/brainSchemas';
import {
  useBrainAccess,
  useBrainInsightsQuery,
} from '../../../lib/api/useBrain';
import type { StockBalanceBatchItem } from '../components/StockBalanceBatchTable';

const SEVERITY_RANK: Readonly<Record<BrainInsightSeverity, number>> = {
  high: 0,
  medium: 1,
  low: 2,
};

function compareInsightsPriority(a: BrainInsight, b: BrainInsight): number {
  const rankDiff = SEVERITY_RANK[a.severity] - SEVERITY_RANK[b.severity];
  if (rankDiff !== 0) return rankDiff;
  const coverA = a.metrics.days_of_cover ?? Number.POSITIVE_INFINITY;
  const coverB = b.metrics.days_of_cover ?? Number.POSITIVE_INFINITY;
  if (coverA !== coverB) return coverA - coverB;
  if (a.insight_type !== b.insight_type) {
    return a.insight_type === 'stockout_risk' ? -1 : 1;
  }
  return 0;
}

/**
 * Encapsulates Cloud-only single branch-scoped Brain insights query for
 * `StockBalancesTab`, O(1) `Map<productId, BrainInsight>` indexing (highest
 * severity per product), and shared `ReorderProposalModal` state.
 * Fires zero Brain calls on BranchLocal, offline, or for Cashiers.
 */
export function useStockBalancesAi(
  branchId: string,
  groupedProducts: ReadonlyArray<
    readonly [string, { readonly items: readonly StockBalanceBatchItem[] }]
  >
) {
  const access = useBrainAccess();
  const [reviewRecommendation, setReviewRecommendation] =
    useState<BrainUpsertReorderRuleRecommendation | null>(null);

  const normalizedBranchId = branchId.trim();
  const insightsQuery = useBrainInsightsQuery(
    { branch_id: normalizedBranchId },
    { enabled: normalizedBranchId.length > 0 }
  );

  const alerts = useMemo<readonly BrainInsight[]>(() => {
    const items = insightsQuery.data?.items ?? [];
    if (items.length === 0) return [];
    return [...items].sort(compareInsightsPriority);
  }, [insightsQuery.data?.items]);

  const insightsByProductId = useMemo<ReadonlyMap<string, BrainInsight>>(() => {
    const map = new Map<string, BrainInsight>();
    for (const insight of alerts) {
      if (!map.has(insight.entity_id)) {
        map.set(insight.entity_id, insight);
      }
    }
    return map;
  }, [alerts]);

  const productNameMap = useMemo<ReadonlyMap<string, string>>(() => {
    const map = new Map<string, string>();
    for (const [productId, group] of groupedProducts) {
      const name = group.items[0]?.balance.product_name;
      if (name) {
        map.set(productId, name);
      }
    }
    return map;
  }, [groupedProducts]);

  return {
    alerts,
    insightsByProductId,
    productNameMap,
    canReadInsights: access.canReadInsights,
    canApproveProposals: access.canApproveProposals,
    reviewRecommendation,
    openReview: (recommendation: BrainUpsertReorderRuleRecommendation) =>
      setReviewRecommendation(recommendation),
    closeReview: () => setReviewRecommendation(null),
  };
}
