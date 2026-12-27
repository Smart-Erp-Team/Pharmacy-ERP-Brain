import { useIsMutating } from '@tanstack/react-query';
import { useMemo, useState } from 'react';
import type { SelectOption } from '../components/ui/Select';
import { useAllBranchesQuery } from '../features/branches';
import { useAuth } from '../hooks/useAuth';
import { syncAdminKeys } from '../lib/api/useLocalNode';
import { formatBranchLabel } from '../lib/formatCurrencyAmount';
import type {
  NormalizedSyncDiscardOperationResponse,
  NormalizedSyncParkOperationResponse,
  SyncConflictStatusFilter,
  SyncOperationResultDto,
} from '../types/api';
import type { ReconciliationStatusFilter } from './syncAdminSchemas';
import type { SyncConflictActionMode } from './SyncConflictActionPanel';

export const SYNC_ADMIN_TABS = ['Blocked Updates', 'Reconciliations'] as const;
export type SyncAdminTab = (typeof SYNC_ADMIN_TABS)[number];

export interface UseSyncAdminStateOptions {
  readonly enabled?: boolean;
}

/** Shared controlled state for Sync Issues & Reviews (modal and Audit page). */
export function useSyncAdminState({
  enabled = true,
}: UseSyncAdminStateOptions = {}) {
  const { currentUser } = useAuth();
  const isBusy = useIsMutating({ mutationKey: syncAdminKeys.mutations() }) > 0;
  const [activeTab, setActiveTab] = useState<SyncAdminTab>('Blocked Updates');

  const [conflictBranchId, setConflictBranchId] = useState('');
  const [conflictStatus, setConflictStatus] =
    useState<SyncConflictStatusFilter>('CONFLICT');
  const [conflictPage, setConflictPage] = useState(1);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [actionMode, setActionMode] = useState<SyncConflictActionMode>('retry');
  const [lastRetry, setLastRetry] = useState<SyncOperationResultDto | null>(
    null
  );
  const [lastPark, setLastPark] =
    useState<NormalizedSyncParkOperationResponse | null>(null);
  const [lastDiscard, setLastDiscard] =
    useState<NormalizedSyncDiscardOperationResponse | null>(null);

  const [recBranchId, setRecBranchId] = useState('');
  const [recStatus, setRecStatus] =
    useState<ReconciliationStatusFilter>('PENDING_REVIEW');
  const [recPage, setRecPage] = useState(1);

  const branchesQuery = useAllBranchesQuery(
    { include_inactive: true },
    { enabled }
  );

  const branchOptions = useMemo<readonly SelectOption[]>(() => {
    const branches = branchesQuery.data ?? [];
    const allowed =
      currentUser?.branch_scope === 'ASSIGNED'
        ? branches.filter((branch) =>
            currentUser.branch_ids.includes(branch.branch_id)
          )
        : branches;
    return [
      { value: '', label: 'All branches' },
      ...allowed.map((branch) => ({
        value: branch.branch_id,
        label: formatBranchLabel({
          branch_code: branch.branch_code,
          name: branch.name,
          branch_id: branch.branch_id,
        }),
      })),
    ];
  }, [branchesQuery.data, currentUser]);

  return {
    isBusy,
    activeTab,
    setActiveTab,
    branchOptions,
    conflictBranchId,
    setConflictBranchId,
    conflictStatus,
    setConflictStatus,
    conflictPage,
    setConflictPage,
    selectedId,
    setSelectedId,
    actionMode,
    setActionMode,
    lastRetry,
    setLastRetry,
    lastPark,
    setLastPark,
    lastDiscard,
    setLastDiscard,
    recBranchId,
    setRecBranchId,
    recStatus,
    setRecStatus,
    recPage,
    setRecPage,
  };
}
