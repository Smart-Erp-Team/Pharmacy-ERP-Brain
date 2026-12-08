/**
 * Pharmacy ERP — BranchLocal Node TanStack Query Hooks
 *
 * Server state for BranchLocal enrollment, activation, sync-now, and reset
 * stays exclusively in TanStack Query (never copied into Zustand).
 */

import {
  useMutation,
  useQuery,
  useQueryClient,
  type UseMutationResult,
  type UseQueryResult,
} from '@tanstack/react-query';
import { useAuthStore } from '../../stores/authStore';
import type {
  ActivateLocalNodeRequest,
  ActivateLocalNodeResult,
  LocalNodeResetResult,
  LocalNodeStatus,
  LocalNodeSyncNowResult,
} from '../../types/api';
import type { ApiNodeTarget } from '../../types/ui';
import { capabilitiesKeys } from '../auth/capabilities';
import { tokenStorage } from '../auth/tokenStorage';
import { invalidateDashboardOverviewQueries } from '../dashboardCache';
import {
  activateLocalNode,
  getLocalNodeStatus,
  resetLocalNode,
  syncLocalNodeNow,
} from './localNodeApi';

export const localNodeKeys = {
  all: ['local-node'] as const,
  status: (node: ApiNodeTarget) =>
    [...localNodeKeys.all, 'status', node] as const,
};

export interface UseLocalNodeStatusQueryOptions {
  readonly enabled?: boolean;
  readonly refetchInterval?: number | false;
}

/**
 * Queries live BranchLocal enrollment & outbox status keyed by active node.
 */
export function useLocalNodeStatusQuery(
  options?: UseLocalNodeStatusQueryOptions
): UseQueryResult<LocalNodeStatus, Error> {
  const activeNode = useAuthStore((state) => state.activeNode);

  return useQuery<LocalNodeStatus, Error>({
    queryKey: localNodeKeys.status(activeNode),
    queryFn: getLocalNodeStatus,
    enabled: options?.enabled,
    refetchInterval: options?.refetchInterval,
  });
}

/**
 * Activates/enrolls a BranchLocal node and refreshes status & capabilities queries.
 */
export function useActivateLocalNodeMutation(): UseMutationResult<
  ActivateLocalNodeResult,
  Error,
  ActivateLocalNodeRequest
> {
  const queryClient = useQueryClient();

  return useMutation<ActivateLocalNodeResult, Error, ActivateLocalNodeRequest>({
    mutationFn: activateLocalNode,
    onSuccess: async () => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: localNodeKeys.all }),
        queryClient.invalidateQueries({ queryKey: capabilitiesKeys.all }),
      ]);
    },
  });
}

/**
 * Triggers an immediate BranchLocal sync cycle and refreshes status queries.
 */
export function useSyncLocalNodeMutation(): UseMutationResult<
  LocalNodeSyncNowResult,
  Error,
  void
> {
  const queryClient = useQueryClient();

  return useMutation<LocalNodeSyncNowResult, Error, void>({
    mutationFn: syncLocalNodeNow,
    onSuccess: async () => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: localNodeKeys.all }),
        invalidateDashboardOverviewQueries(queryClient),
      ]);
    },
  });
}

/**
 * Resets a BranchLocal node, clears `branchLocal` tokens (and resets auth store
 * if currently on `'branchLocal'`), and refreshes status & capabilities queries.
 */
export function useResetLocalNodeMutation(): UseMutationResult<
  LocalNodeResetResult,
  Error,
  void
> {
  const queryClient = useQueryClient();

  return useMutation<LocalNodeResetResult, Error, void>({
    mutationFn: resetLocalNode,
    onSuccess: async () => {
      tokenStorage.clearTokens('branchLocal');
      if (useAuthStore.getState().activeNode === 'branchLocal') {
        useAuthStore.getState().resetSession();
      }
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: localNodeKeys.all }),
        queryClient.invalidateQueries({ queryKey: capabilitiesKeys.all }),
      ]);
    },
  });
}
