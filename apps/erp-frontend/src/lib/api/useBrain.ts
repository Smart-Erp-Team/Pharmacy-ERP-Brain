/**
 * Pharmacy ERP — Quadruple-Locked Cloud-Only Brain TanStack Query Hooks
 *
 * Every Brain query sets `networkMode: 'online'`, `retry: false`,
 * `refetchOnWindowFocus: false`, forwards `AbortSignal`, and gates `enabled`
 * on `isAuthenticated && !isSwitchingNode && activeNode === 'cloud' &&
 * runtime === 'Cloud' && online && hasPermission`.
 */

import { useCallback } from 'react';
import {
  keepPreviousData,
  useMutation,
  useQuery,
  useQueryClient,
  type QueryClient,
  type UseMutationResult,
  type UseQueryResult,
} from '@tanstack/react-query';
import { useAuth } from '../../hooks/useAuth';
import { useOnlineStatus } from '../../hooks/useOnlineStatus';
import { useAuthStore } from '../../stores/authStore';
import type { RuntimeMode } from '../../types/api';
import type { ApiNodeTarget } from '../../types/ui';
import {
  canApproveBrainProposals,
  canReadBrainInsights,
  canReadBrainJobs,
} from '../auth/permissions';
import {
  brainKeys,
  invalidateAfterProposalDecision,
  PRODUCTS_REORDER_RULES_KEY,
} from '../brainCache';
import {
  createProposalFromRecommendation,
  decideBrainProposal,
  getBrainHealth,
  getBrainProposal,
  getLatestForecast,
  listBrainInsights,
  listBrainJobs,
  listBrainProposals,
  listBrainRecommendations,
} from './brainApi';
import { isBrainClientError } from './brainClient';
import { getPrimaryBrainIssue } from './brainErrorFormatting';
import {
  brainUpsertReorderRuleProposalSchema,
  type BrainActionProposal,
  type BrainActionResult,
  type BrainApprovalRequest,
  type BrainForecast,
  type BrainHealth,
  type BrainInsightList,
  type BrainInsightsQueryParams,
  type BrainJobStatusList,
  type BrainProposalList,
  type BrainProposalsQueryParams,
  type BrainRecommendationList,
  type BrainRecommendationsQueryParams,
  type BrainUpsertReorderRuleProposal,
} from './brainSchemas';

export interface UseBrainQueryOptions {
  readonly enabled?: boolean;
}

export interface BrainAccessState {
  readonly canReadInsights: boolean;
  readonly canApproveProposals: boolean;
  readonly canReadJobs: boolean;
  readonly isCloudReady: boolean;
  readonly isOnline: boolean;
  readonly activeNode: ApiNodeTarget;
  readonly runtime: RuntimeMode | null;
  readonly canAccessBranch: (branchId: string) => boolean;
}

export function useBrainAccess(): BrainAccessState {
  const {
    isAuthenticated,
    activeNode,
    runtime,
    currentUser,
    canAccessBranch,
  } = useAuth();
  const isSwitchingNode = useAuthStore((state) => state.isSwitchingNode);
  const isOnline = useOnlineStatus();

  const isCloudReady =
    isAuthenticated &&
    !isSwitchingNode &&
    activeNode === 'cloud' &&
    runtime === 'Cloud' &&
    isOnline;

  return {
    canReadInsights:
      isCloudReady && canReadBrainInsights(runtime, currentUser),
    canApproveProposals:
      isCloudReady && canApproveBrainProposals(runtime, currentUser),
    canReadJobs: isCloudReady && canReadBrainJobs(runtime, currentUser),
    isCloudReady,
    isOnline,
    activeNode,
    runtime,
    canAccessBranch,
  };
}

export function useBrainInsightsQuery(
  params?: BrainInsightsQueryParams,
  options?: UseBrainQueryOptions
): UseQueryResult<BrainInsightList> {
  const access = useBrainAccess();

  return useQuery({
    queryKey: brainKeys.insightList(params),
    queryFn: ({ signal }) => listBrainInsights(params, signal),
    enabled: access.canReadInsights && (options?.enabled ?? true),
    networkMode: 'online',
    retry: false,
    refetchOnWindowFocus: false,
  });
}

export function useBrainRecommendationsQuery(
  params?: BrainRecommendationsQueryParams,
  options?: UseBrainQueryOptions
): UseQueryResult<BrainRecommendationList> {
  const access = useBrainAccess();

  return useQuery({
    queryKey: brainKeys.recommendationList(params),
    queryFn: ({ signal }) => listBrainRecommendations(params, signal),
    enabled: access.canReadInsights && (options?.enabled ?? true),
    networkMode: 'online',
    retry: false,
    refetchOnWindowFocus: false,
  });
}

export function useBrainForecastQuery(
  productId: string | null | undefined,
  branchId: string | null | undefined,
  options?: UseBrainQueryOptions
): UseQueryResult<BrainForecast> {
  const access = useBrainAccess();
  const normalizedProductId = productId?.trim() ?? '';
  const normalizedBranchId = branchId?.trim() ?? '';

  return useQuery({
    queryKey: brainKeys.forecast(normalizedProductId, normalizedBranchId),
    queryFn: ({ signal }) =>
      getLatestForecast(normalizedProductId, normalizedBranchId, signal),
    enabled:
      access.canReadInsights &&
      normalizedProductId.length > 0 &&
      normalizedBranchId.length > 0 &&
      access.canAccessBranch(normalizedBranchId) &&
      (options?.enabled ?? true),
    networkMode: 'online',
    retry: false,
    refetchOnWindowFocus: false,
  });
}

export function useBrainProposalsQuery(
  params?: BrainProposalsQueryParams,
  options?: UseBrainQueryOptions
): UseQueryResult<BrainProposalList> {
  const access = useBrainAccess();

  return useQuery({
    queryKey: brainKeys.proposalList(params),
    queryFn: ({ signal }) => listBrainProposals(params, signal),
    placeholderData: keepPreviousData,
    enabled: access.canReadInsights && (options?.enabled ?? true),
    networkMode: 'online',
    retry: false,
    refetchOnWindowFocus: false,
  });
}

export function useBrainProposalQuery(
  proposalId: string | null | undefined,
  options?: UseBrainQueryOptions
): UseQueryResult<BrainActionProposal> {
  const access = useBrainAccess();
  const normalizedId = proposalId?.trim() ?? '';

  return useQuery({
    queryKey: brainKeys.proposalDetail(normalizedId),
    queryFn: ({ signal }) => getBrainProposal(normalizedId, signal),
    enabled:
      access.canReadInsights &&
      normalizedId.length > 0 &&
      (options?.enabled ?? true),
    networkMode: 'online',
    retry: false,
    refetchOnWindowFocus: false,
  });
}

export function useBrainHealthQuery(
  options?: UseBrainQueryOptions
): UseQueryResult<BrainHealth> {
  const access = useBrainAccess();

  return useQuery({
    queryKey: brainKeys.health(),
    queryFn: ({ signal }) => getBrainHealth(signal),
    enabled: access.canReadJobs && (options?.enabled ?? true),
    networkMode: 'online',
    retry: false,
    refetchOnWindowFocus: false,
  });
}

export function useBrainJobsQuery(
  options?: UseBrainQueryOptions
): UseQueryResult<BrainJobStatusList> {
  const access = useBrainAccess();

  return useQuery({
    queryKey: brainKeys.jobs(),
    queryFn: ({ signal }) => listBrainJobs(signal),
    enabled: access.canReadJobs && (options?.enabled ?? true),
    networkMode: 'online',
    retry: false,
    refetchOnWindowFocus: false,
  });
}

export function useCreateProposalMutation(): UseMutationResult<
  BrainActionProposal,
  Error,
  string
> {
  const queryClient = useQueryClient();

  return useMutation({
    mutationFn: (recommendationId: string) =>
      createProposalFromRecommendation(recommendationId),
    networkMode: 'online',
    retry: false,
    onSuccess: (proposal) => {
      queryClient.setQueryData(brainKeys.proposalDetail(proposal.id), proposal);
      void queryClient.invalidateQueries({ queryKey: brainKeys.proposals() });
    },
  });
}

export interface DecideBrainProposalVariables {
  readonly proposalId: string;
  readonly payload: BrainApprovalRequest;
  readonly branchId?: string | null;
  readonly productId?: string | null;
}

function shouldInvalidateAfterApproveError(error: unknown): boolean {
  if (!isBrainClientError(error)) {
    return true;
  }
  if (
    error.code === 'TIMEOUT' ||
    error.code === 'DEPENDENCY_UNAVAILABLE' ||
    error.code === 'NETWORK_ERROR' ||
    error.code === 'INTERNAL_ERROR' ||
    error.status === 503 ||
    (error.status !== undefined && error.status >= 500)
  ) {
    return true;
  }
  return getPrimaryBrainIssue(error) === 'EXECUTION_IN_PROGRESS';
}

export function useDecideProposalMutation(): UseMutationResult<
  BrainActionResult | null,
  Error,
  DecideBrainProposalVariables
> {
  const queryClient = useQueryClient();

  return useMutation({
    mutationFn: ({ proposalId, payload }: DecideBrainProposalVariables) =>
      decideBrainProposal(proposalId, payload),
    networkMode: 'online',
    retry: false,
    onSuccess: (result, variables) => {
      if (variables.payload.decision === 'approved') {
        void invalidateAfterProposalDecision(queryClient, {
          branchId: variables.branchId,
          productId: variables.productId,
          outcome: result?.outcome,
        });
        return;
      }

      void Promise.all([
        queryClient.invalidateQueries({ queryKey: brainKeys.proposals() }),
        queryClient.invalidateQueries({ queryKey: brainKeys.insights() }),
        queryClient.invalidateQueries({
          queryKey: brainKeys.recommendations(),
        }),
      ]);
    },
    onError: (error, variables) => {
      if (
        variables.payload.decision === 'approved' &&
        shouldInvalidateAfterApproveError(error)
      ) {
        void Promise.all([
          queryClient.invalidateQueries({ queryKey: brainKeys.proposals() }),
          queryClient.invalidateQueries({
            queryKey: PRODUCTS_REORDER_RULES_KEY,
          }),
        ]);
      }
    },
  });
}

const REUSABLE_PROPOSAL_PRIORITY: Readonly<Record<string, number>> = {
  pending: 0,
  executing: 1,
  failed: 2,
};

function parseReusableReorderProposal(
  value: unknown,
  recommendationId: string
): BrainUpsertReorderRuleProposal | null {
  const parsed = brainUpsertReorderRuleProposalSchema.safeParse(value);
  if (!parsed.success) {
    return null;
  }
  const proposal = parsed.data;
  if (
    proposal.recommendation_id !== recommendationId ||
    !(proposal.status in REUSABLE_PROPOSAL_PRIORITY)
  ) {
    return null;
  }
  return proposal;
}

/**
 * Finds an existing cached `upsert_reorder_rule` proposal (`pending`,
 * `executing`, or `failed`) matching `recommendationId` so opening a
 * recommendation reuses its existing `idempotency_key` (D-43 integrity).
 */
export function findCachedProposalForRecommendation(
  queryClient: QueryClient,
  recommendationId: string
): BrainUpsertReorderRuleProposal | null {
  const normalizedId = recommendationId.trim();
  if (!normalizedId) {
    return null;
  }

  const entries = queryClient.getQueriesData<unknown>({
    queryKey: brainKeys.proposals(),
  });

  const matches: BrainUpsertReorderRuleProposal[] = [];

  for (const [, data] of entries) {
    if (!data || typeof data !== 'object') {
      continue;
    }
    if ('items' in data && Array.isArray(data.items)) {
      for (const item of data.items) {
        const match = parseReusableReorderProposal(item, normalizedId);
        if (match) {
          matches.push(match);
        }
      }
    } else {
      const match = parseReusableReorderProposal(data, normalizedId);
      if (match) {
        matches.push(match);
      }
    }
  }

  if (matches.length === 0) {
    return null;
  }

  matches.sort(
    (a, b) =>
      (REUSABLE_PROPOSAL_PRIORITY[a.status] ?? 99) -
      (REUSABLE_PROPOSAL_PRIORITY[b.status] ?? 99)
  );
  return matches[0] ?? null;
}

/**
 * Forces a fresh `GET /proposals/{id}` fetch (e.g. after `409 HASH_MISMATCH`)
 * through TanStack Query without importing `brainApi` into UI components.
 */
export function useRefreshBrainProposal(): (
  proposalId: string
) => Promise<BrainActionProposal> {
  const queryClient = useQueryClient();

  return useCallback(
    (proposalId: string) =>
      queryClient.fetchQuery({
        queryKey: brainKeys.proposalDetail(proposalId),
        queryFn: ({ signal }) => getBrainProposal(proposalId, signal),
        staleTime: 0,
      }),
    [queryClient]
  );
}
