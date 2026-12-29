import { useMemo, useState } from 'react';
import { useAuth } from '../../../hooks/useAuth';
import { formatBrainError } from '../../../lib/api/brainErrorFormatting';
import type { BrainUpsertReorderRuleRecommendation } from '../../../lib/api/brainSchemas';
import {
  useBrainAccess,
  useBrainInsightsQuery,
  useBrainProposalsQuery,
} from '../../../lib/api/useBrain';
import { canReadBrainInsights } from '../../../lib/auth/permissions';
import { formatBranchLabel } from '../../../lib/formatCurrencyAmount';
import type { Product } from '../../../types/api';
import { useBranchesQuery } from '../../branches';

export interface DashboardAiReviewTarget {
  readonly recommendation: BrainUpsertReorderRuleRecommendation;
  readonly product: Product | null;
  readonly branchLabel: string | null;
}

const DASHBOARD_ALERT_LIMIT = 3;
const PROPOSALS_COUNT_LIMIT = 200;

export function useDashboardAiInsights(activeBranchId: string | null) {
  const { currentUser } = useAuth();
  const access = useBrainAccess();
  const [reviewTarget, setReviewTarget] =
    useState<DashboardAiReviewTarget | null>(null);

  const isEligible =
    access.activeNode === 'cloud' &&
    canReadBrainInsights(access.runtime, currentUser);

  const insightsQuery = useBrainInsightsQuery(
    activeBranchId ? { branch_id: activeBranchId } : undefined,
    { enabled: isEligible }
  );
  const proposalsQuery = useBrainProposalsQuery(
    { status: 'pending', limit: PROPOSALS_COUNT_LIMIT },
    { enabled: isEligible }
  );
  const branchesQuery = useBranchesQuery(
    { page: 1, page_size: 100, include_inactive: true },
    { enabled: isEligible && access.isOnline }
  );

  const branchNameMap = useMemo(() => {
    const map = new Map<string, string>();
    for (const branch of branchesQuery.data?.items ?? []) {
      map.set(branch.branch_id, formatBranchLabel(branch));
    }
    return map;
  }, [branchesQuery.data?.items]);

  const rawPending = proposalsQuery.data?.items ?? [];
  const filteredPendingCount = activeBranchId
    ? rawPending.filter(
        (proposal) =>
          proposal.tool_name === 'upsert_reorder_rule' &&
          proposal.arguments.branch_id === activeBranchId
      ).length
    : rawPending.length;
  const isSaturated = rawPending.length >= PROPOSALS_COUNT_LIMIT;
  const pendingCountLabel =
    isSaturated && filteredPendingCount > 0
      ? filteredPendingCount >= PROPOSALS_COUNT_LIMIT
        ? `${PROPOSALS_COUNT_LIMIT}+`
        : `${filteredPendingCount}+`
      : String(filteredPendingCount);

  return {
    isEligible,
    isOnline: access.isOnline,
    canApproveProposals: access.canApproveProposals,
    insightsQuery,
    topInsights: (insightsQuery.data?.items ?? []).slice(
      0,
      DASHBOARD_ALERT_LIMIT
    ),
    branchNameMap,
    filteredPendingCount,
    pendingCountLabel,
    errorFeedback: insightsQuery.isError
      ? formatBrainError(insightsQuery.error)
      : null,
    reviewTarget,
    openReview: (
      recommendation: BrainUpsertReorderRuleRecommendation,
      product: Product | null,
      branchId: string
    ) =>
      setReviewTarget({
        recommendation,
        product,
        branchLabel: branchNameMap.get(branchId) ?? null,
      }),
    closeReview: () => setReviewTarget(null),
  };
}
