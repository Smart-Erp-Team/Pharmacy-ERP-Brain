import {
  formatApiErrorMessage,
  getServerSupportTraceId,
} from './errorFormatting';
/**
 * Pharmacy ERP — BranchLocal Node TanStack Query Hooks
 *
 * Server state for BranchLocal enrollment, activation, sync-now, and reset
 * stays exclusively in TanStack Query (never copied into Zustand).
 */

import {
  keepPreviousData,
  useIsMutating,
  useMutation,
  useQuery,
  useQueryClient,
  type UseMutationResult,
  type UseQueryResult,
} from '@tanstack/react-query';
import { toast } from '../toast';
import { useAuthStore } from '../../stores/authStore';
import type {
  ActivateLocalNodeRequest,
  ActivateLocalNodeResult,
  DiscardSyncOperationRequest,
  ListSyncConflictsQueryParams,
  ListSyncReconciliationsQueryParams,
  LocalNodeResetResult,
  LocalNodeStatus,
  LocalNodeSyncNowResult,
  NormalizedSyncConflictItem,
  NormalizedSyncConflictReconciliation,
  NormalizedSyncDiscardOperationResponse,
  PagedResult,
  ResolveSyncReconciliationRequest,
  RetrySyncOperationRequest,
  SyncOperationResultDto,
} from '../../types/api';
import type { ApiNodeTarget } from '../../types/ui';
import { capabilitiesKeys } from '../auth/capabilities';
import { tokenStorage } from '../auth/tokenStorage';
import {
  invalidateDashboardOverviewQueries,
  DASHBOARD_OVERVIEW_QUERY_KEY,
} from '../dashboardCache';
import {
  activateLocalNode,
  discardSyncOperation,
  getLocalNodeStatus,
  listSyncConflicts,
  listSyncReconciliations,
  resetLocalNode,
  resolveSyncReconciliation,
  retrySyncOperation,
  syncLocalNodeNow,
} from './localNodeApi';

export const localNodeKeys = {
  all: ['local-node'] as const,
  sync: ['local-node', 'sync-now'] as const,
  status: (node: ApiNodeTarget) =>
    [...localNodeKeys.all, 'status', node] as const,
};

export const syncAdminKeys = {
  all: ['sync-admin'] as const,
  mutations: () => [...syncAdminKeys.all, 'mutation'] as const,
  retryMutation: () => [...syncAdminKeys.mutations(), 'retry'] as const,
  discardMutation: () => [...syncAdminKeys.mutations(), 'discard'] as const,
  resolveMutation: () => [...syncAdminKeys.mutations(), 'resolve'] as const,
  conflicts: () => [...syncAdminKeys.all, 'conflicts'] as const,
  conflictsList: (params?: ListSyncConflictsQueryParams) =>
    [...syncAdminKeys.conflicts(), params ?? {}] as const,
  reconciliations: () => [...syncAdminKeys.all, 'reconciliations'] as const,
  reconciliationsList: (params?: ListSyncReconciliationsQueryParams) =>
    [...syncAdminKeys.reconciliations(), params ?? {}] as const,
};

export interface UseLocalNodeStatusQueryOptions {
  readonly enabled?: boolean;
  readonly verifyOnMount?: boolean;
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
    placeholderData: keepPreviousData,
    ...(options?.verifyOnMount ? { refetchOnMount: 'always' as const } : {}),
    // The local service can remain reachable without internet.
    networkMode: 'always',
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
    networkMode: 'always',
    retry: false,
    onSuccess: async () => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: localNodeKeys.all }),
        queryClient.invalidateQueries({ queryKey: capabilitiesKeys.all }),
      ]);
    },
  });
}

function syncNotice(result: LocalNodeSyncNowResult): {
  level: 'success' | 'warning';
  message: string;
} {
  if (result.conflict_halted)
    return {
      level: 'warning',
      message:
        'Sync paused due to a conflict. An admin can review it from Sync Issues on Central Office.',
    };
  if (result.had_transient_failure)
    return {
      level: 'warning',
      message: 'Cloud temporarily unreachable; pending items remain queued.',
    };
  if (!result.executed)
    return {
      level: 'warning',
      message: 'Sync did not run. ' + result.pending_outbox_count + ' pending.',
    };
  if (result.pending_outbox_count > 0)
    return {
      level: 'warning',
      message:
        result.synced_operations_count === 0
          ? 'Could not sync yet. ' +
            result.pending_outbox_count +
            ' pending update(s) remain queued. Check connection or terminal sign-in.'
          : 'Synced ' +
            result.synced_operations_count +
            ' update(s); ' +
            result.pending_outbox_count +
            ' still pending.',
    };
  return {
    level: 'success',
    message:
      'Synced ' +
      result.synced_operations_count +
      ' operation(s); ' +
      result.pending_outbox_count +
      ' pending.',
  };
}

function captureLocalSession() {
  const user = useAuthStore.getState().currentUser;
  const generation = tokenStorage.getSessionGeneration('branchLocal');
  return () => {
    const active = useAuthStore.getState();
    return (
      active.activeNode === 'branchLocal' &&
      tokenStorage.getActiveNode() === 'branchLocal' &&
      generation === tokenStorage.getSessionGeneration('branchLocal') &&
      active.currentUser?.user_id === user?.user_id &&
      active.currentUser?.organization_id === user?.organization_id
    );
  };
}

export function useSyncLocalNodeMutation() {
  const queryClient = useQueryClient();
  const syncFilter = { mutationKey: localNodeKeys.sync };
  const syncing = useIsMutating(syncFilter) > 0;
  const mutation = useMutation({
    ...syncFilter,
    mutationFn: syncLocalNodeNow,
    networkMode: 'always',
    retry: false,
    onMutate: captureLocalSession,
    onSuccess: async (res: LocalNodeSyncNowResult, _variables, isCurrent) => {
      if (!isCurrent()) return;
      const inbound = res.pull_pages_applied > 0 || res.bootstrap_applied;
      const changed = inbound || res.synced_operations_count > 0;
      const session = useAuthStore.getState();
      if (inbound && session.isAuthenticated) {
        try {
          await session.refreshCurrentUser();
        } catch (error) {
          if (
            isCurrent() &&
            useAuthStore.getState().currentUser === session.currentUser
          )
            toast.warning(
              'Sync finished, but permissions could not be refreshed. Refresh the page before continuing.',
              { supportRef: getServerSupportTraceId(error) }
            );
        }
      }
      if (!isCurrent()) return;
      const alwaysRefresh = (root: unknown) =>
        root === localNodeKeys.all[0] ||
        root === DASHBOARD_OVERVIEW_QUERY_KEY[0];
      const branchRead = (root: unknown) =>
        changed && !alwaysRefresh(root) && root !== capabilitiesKeys.all[0];
      // Invalidation alone reuses pending first reads. Discard their pre-sync snapshots,
      // including inactive pages which could otherwise turn fresh after invalidation.
      await queryClient.cancelQueries({
        predicate: ({ queryKey, state }) =>
          state.fetchStatus !== 'idle' &&
          (alwaysRefresh(queryKey[0]) || branchRead(queryKey[0])),
      });
      if (!isCurrent()) return;
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: localNodeKeys.all }),
        invalidateDashboardOverviewQueries(queryClient),
        changed &&
          queryClient.invalidateQueries({
            predicate: ({ queryKey }) => branchRead(queryKey[0]),
          }),
      ]);
    },
  });
  function syncNow() {
    // Check the cache synchronously as both buttons may fire before React re-renders.
    if (queryClient.isMutating(syncFilter)) return;
    const isCurrent = captureLocalSession();
    if (!isCurrent()) return;
    mutation.mutate(undefined, {
      onSuccess: (res) => {
        if (!isCurrent()) return;
        const { level, message } = syncNotice(res);
        toast[level](message);
      },
      onError: (error) => {
        if (isCurrent())
          toast.error(
            formatApiErrorMessage(error, 'Failed to sync local node.'),
            { supportRef: getServerSupportTraceId(error) }
          );
      },
    });
  }
  return { ...mutation, syncNow, isSyncing: syncing || mutation.isPending };
}

/**
 * Resets a BranchLocal node, clears `branchLocal` tokens (and resets auth store
 * if currently on `'branchLocal'`), and refreshes status & capabilities queries.
 */
export function useResetLocalNodeMutation(
  onCleared?: (result: LocalNodeResetResult) => void
): UseMutationResult<LocalNodeResetResult, Error, void> {
  const queryClient = useQueryClient();

  return useMutation<LocalNodeResetResult, Error, void>({
    retry: false,
    networkMode: 'always',
    onError: async () => {
      if (useAuthStore.getState().activeNode === 'branchLocal') {
        await queryClient.refetchQueries({
          queryKey: localNodeKeys.status('branchLocal'),
          type: 'active',
        });
      }
    },
    mutationFn: async () => {
      const result = await resetLocalNode();
      if (!result.reset || !result.local_data_cleared)
        throw new Error(result.message);
      return result;
    },
    onSuccess: (res) => {
      if (
        useAuthStore.getState().activeNode !== 'branchLocal' ||
        tokenStorage.getActiveNode() !== 'branchLocal'
      ) {
        tokenStorage.clearTokens('branchLocal');
        return;
      }
      useAuthStore.getState().resetSession();
      queryClient.setQueryData<LocalNodeStatus>(
        localNodeKeys.status('branchLocal'),
        {
          runtime_mode: 'BranchLocal',
          is_enrolled: res.is_enrolled,
          pending_outbox_count: 0,
          organization_id: null,
          branch_id: null,
          branch_name: null,
          branch_code: null,
          last_bootstrap_at: null,
          cloud_base_url: null,
        }
      );
      onCleared?.(res);
      void queryClient.invalidateQueries({ queryKey: localNodeKeys.all });
      void queryClient.invalidateQueries({ queryKey: capabilitiesKeys.all });
    },
  });
}

export interface RetrySyncOperationVariables {
  readonly operationId: string;
  readonly payload: RetrySyncOperationRequest;
  readonly idempotencyKey?: string;
}

/**
 * Cloud-only Org Admin mutation retrying a head-of-line conflicted sync operation.
 */
export function useRetrySyncOperationMutation(): UseMutationResult<
  SyncOperationResultDto,
  Error,
  RetrySyncOperationVariables
> {
  const queryClient = useQueryClient();

  return useMutation<
    SyncOperationResultDto,
    Error,
    RetrySyncOperationVariables
  >({
    mutationKey: syncAdminKeys.retryMutation(),
    mutationFn: ({ operationId, payload, idempotencyKey }) =>
      retrySyncOperation(operationId, payload, { idempotencyKey }),
    retry: false,
    onSuccess: async () => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: syncAdminKeys.conflicts() }),
        queryClient.invalidateQueries({
          queryKey: syncAdminKeys.reconciliations(),
        }),
        invalidateDashboardOverviewQueries(queryClient),
      ]);
    },
  });
}

export interface UseSyncAdminListQueryOptions {
  readonly enabled?: boolean;
  readonly refetchInterval?: number | false;
}

/**
 * Cloud-only query listing conflicted, discarded, or failed sync operations.
 */
export function useSyncConflictsQuery(
  params?: ListSyncConflictsQueryParams,
  options?: UseSyncAdminListQueryOptions
): UseQueryResult<PagedResult<NormalizedSyncConflictItem>, Error> {
  return useQuery<PagedResult<NormalizedSyncConflictItem>, Error>({
    queryKey: syncAdminKeys.conflictsList(params),
    queryFn: () => listSyncConflicts(params),
    placeholderData: keepPreviousData,
    enabled: options?.enabled,
    refetchInterval: options?.refetchInterval,
  });
}

export interface DiscardSyncOperationVariables {
  readonly operationId: string;
  readonly payload: DiscardSyncOperationRequest;
  readonly idempotencyKey?: string;
}

/**
 * Cloud-only Org Admin mutation quarantining a head-of-line conflicted operation.
 */
export function useDiscardSyncOperationMutation(): UseMutationResult<
  NormalizedSyncDiscardOperationResponse,
  Error,
  DiscardSyncOperationVariables
> {
  const queryClient = useQueryClient();

  return useMutation<
    NormalizedSyncDiscardOperationResponse,
    Error,
    DiscardSyncOperationVariables
  >({
    mutationKey: syncAdminKeys.discardMutation(),
    mutationFn: ({ operationId, payload, idempotencyKey }) =>
      discardSyncOperation(operationId, payload, { idempotencyKey }),
    retry: false,
    onSuccess: async () => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: syncAdminKeys.conflicts() }),
        queryClient.invalidateQueries({
          queryKey: syncAdminKeys.reconciliations(),
        }),
        invalidateDashboardOverviewQueries(queryClient),
      ]);
    },
  });
}

/**
 * Cloud-only query listing post-discard sync conflict reconciliation items.
 */
export function useSyncReconciliationsQuery(
  params?: ListSyncReconciliationsQueryParams,
  options?: UseSyncAdminListQueryOptions
): UseQueryResult<PagedResult<NormalizedSyncConflictReconciliation>, Error> {
  return useQuery<PagedResult<NormalizedSyncConflictReconciliation>, Error>({
    queryKey: syncAdminKeys.reconciliationsList(params),
    queryFn: () => listSyncReconciliations(params),
    placeholderData: keepPreviousData,
    enabled: options?.enabled,
    refetchInterval: options?.refetchInterval,
  });
}

export interface ResolveSyncReconciliationVariables {
  readonly reconciliationId: string;
  readonly payload: ResolveSyncReconciliationRequest;
  readonly idempotencyKey?: string;
}

/**
 * Cloud-only Org Admin mutation signing off on a `PENDING_REVIEW` reconciliation item.
 */
export function useResolveSyncReconciliationMutation(): UseMutationResult<
  NormalizedSyncConflictReconciliation,
  Error,
  ResolveSyncReconciliationVariables
> {
  const queryClient = useQueryClient();

  return useMutation<
    NormalizedSyncConflictReconciliation,
    Error,
    ResolveSyncReconciliationVariables
  >({
    mutationKey: syncAdminKeys.resolveMutation(),
    mutationFn: ({ reconciliationId, payload, idempotencyKey }) =>
      resolveSyncReconciliation(reconciliationId, payload, { idempotencyKey }),
    retry: false,
    onSuccess: async () => {
      await Promise.all([
        queryClient.invalidateQueries({
          queryKey: syncAdminKeys.reconciliations(),
        }),
        queryClient.invalidateQueries({ queryKey: syncAdminKeys.conflicts() }),
      ]);
    },
  });
}
