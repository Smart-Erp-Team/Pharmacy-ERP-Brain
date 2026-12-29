import { useMemo, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { useAllBranchesQuery } from '../../../features/branches';
import { useAuth } from '../../../hooks/useAuth';
import { queryErrorFeedback } from '../../../lib/api/errorFormatting';
import { canRetrySync } from '../../../lib/auth/permissions';
import { formatBranchLabel } from '../../../lib/formatCurrencyAmount';

export type AuditTabId = 'sync' | 'batches' | 'ledger' | 'locations';

export const AUDIT_TAB_LABELS: Readonly<Record<AuditTabId, string>> = {
  sync: 'Sync Issues & Reviews',
  batches: 'Batch Expiry & Recall Audit',
  ledger: 'Stock Movement Log',
  locations: 'Shelf Locations',
};

const LABEL_TO_TAB = new Map<string, AuditTabId>([
  [AUDIT_TAB_LABELS.sync, 'sync'],
  [AUDIT_TAB_LABELS.batches, 'batches'],
  [AUDIT_TAB_LABELS.ledger, 'ledger'],
  [AUDIT_TAB_LABELS.locations, 'locations'],
]);

function isAuditTabId(value: string | null): value is AuditTabId {
  return (
    value === 'sync' ||
    value === 'batches' ||
    value === 'ledger' ||
    value === 'locations'
  );
}

export function useAuditAndSettingsState() {
  const { currentUser, runtime, hasRole, branchScope, branchIds } = useAuth();
  const [searchParams, setSearchParams] = useSearchParams();
  const canViewSync = canRetrySync(runtime, currentUser);
  const canViewLocations = hasRole('Admin');

  const availableTabs = useMemo<readonly AuditTabId[]>(() => {
    const list: AuditTabId[] = [];
    if (canViewSync) list.push('sync');
    list.push('batches', 'ledger');
    if (canViewLocations) list.push('locations');
    return list;
  }, [canViewLocations, canViewSync]);

  const rawTab = searchParams.get('tab');
  const isLegacyAiTab = rawTab === 'ai';
  const activeTab: AuditTabId =
    isAuditTabId(rawTab) && availableTabs.includes(rawTab) ? rawTab : 'batches';

  const needsBranches =
    !isLegacyAiTab && (activeTab === 'ledger' || activeTab === 'locations');
  const branchesQuery = useAllBranchesQuery(
    { include_inactive: true },
    { enabled: needsBranches }
  );
  const allowedBranches = useMemo(() => {
    const all = branchesQuery.data ?? [];
    if (branchScope === 'ALL') return all;
    const allowed = new Set(branchIds);
    return all.filter((b) => allowed.has(b.branch_id));
  }, [branchIds, branchScope, branchesQuery.data]);

  const [selectedBranchId, setSelectedBranchId] = useState('');
  const effectiveBranchId = allowedBranches.some(
    (b) => b.branch_id === selectedBranchId
  )
    ? selectedBranchId
    : (allowedBranches.find((b) => b.is_active)?.branch_id ??
      allowedBranches[0]?.branch_id ??
      '');

  const branchOptions = useMemo(
    () =>
      allowedBranches.map((branch) => ({
        value: branch.branch_id,
        label: formatBranchLabel(branch),
      })),
    [allowedBranches]
  );

  const branchesError =
    needsBranches && branchesQuery.isError
      ? queryErrorFeedback(branchesQuery.error, {
          fallbackTitle: 'Unable to load branches',
          fallbackMessage: 'Could not load the branch list.',
        })
      : null;

  const handleTabChange = (label: string) => {
    const nextTab = LABEL_TO_TAB.get(label);
    if (!nextTab || !availableTabs.includes(nextTab)) return;
    const next = new URLSearchParams(searchParams);
    next.set('tab', nextTab);
    setSearchParams(next, { replace: true });
  };

  return {
    canViewSync,
    canViewLocations,
    availableTabs,
    isLegacyAiTab,
    activeTab,
    effectiveBranchId,
    branchesQuery,
    branchSelectorProps: {
      branchesError,
      isPending: branchesQuery.isPending,
      isFetching: branchesQuery.isFetching,
      branchOptions,
      selectedBranchId: effectiveBranchId,
      onRetry: () => void branchesQuery.refetch(),
      onSelectBranch: setSelectedBranchId,
    },
    handleTabChange,
  };
}
