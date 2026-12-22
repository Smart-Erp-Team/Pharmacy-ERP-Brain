import { useMemo } from 'react';
import { useAuth } from '../../../hooks/useAuth';
import { useLocalNodeStatusQuery } from '../../../lib/api/useLocalNode';
import { canReadSales } from '../../../lib/auth/permissions';
import { buildBranchLabelMap } from '../components/invoices/invoiceFormatters';
import { useAllBranchesQuery, type Branch } from '../../branches';

export function useSalesAccess() {
  const auth = useAuth();
  const { branchScope, branchIds, activeBranchId, scopes, runtime } = auth;
  const localNodeStatus = useLocalNodeStatusQuery({
    enabled: runtime === 'BranchLocal',
  });
  const enrolledBranchId =
    runtime === 'BranchLocal'
      ? localNodeStatus.data?.branch_id?.trim() || null
      : null;
  const all = branchScope === 'ALL';
  const enrolledAllowed =
    enrolledBranchId !== null && (all || branchIds.includes(enrolledBranchId));
  const fallbackBranch = all
    ? (activeBranchId ?? '')
    : activeBranchId && branchIds.includes(activeBranchId)
      ? activeBranchId
      : (branchIds[0] ?? '');
  const initialBranch =
    runtime === 'BranchLocal' && enrolledAllowed
      ? enrolledBranchId
      : fallbackBranch;
  const writeBranchId =
    runtime === 'BranchLocal'
      ? enrolledAllowed
        ? enrolledBranchId
        : all
          ? ''
          : fallbackBranch
      : fallbackBranch;
  const canRead = canReadSales(scopes) && (all || Boolean(initialBranch));
  return {
    ...auth,
    all,
    enrolledBranchId,
    initialBranch,
    writeBranchId,
    localNodeStatusLoading:
      runtime === 'BranchLocal' && localNodeStatus.isPending,
    canRead,
  };
}

// A single assigned reader still needs the directory on a cold detail link.
// History filters never change the POS terminal or its active cart.
export function useSalesBranches() {
  const access = useSalesAccess();
  const { branchIds, all, runtime, initialBranch, canRead } = access;
  const query = useAllBranchesQuery(
    { include_inactive: false },
    { enabled: canRead }
  );
  const branches = useMemo(
    () =>
      (query.data ?? []).filter(
        (branch) => all || branchIds.includes(branch.branch_id)
      ),
    [all, branchIds, query.data]
  );
  const showBranchFilter = all || (runtime === 'Cloud' && branchIds.length > 1);
  const resolveBranch = (value: string) =>
    showBranchFilter && (all || branchIds.includes(value))
      ? value
      : initialBranch;
  return {
    access,
    branches,
    all,
    showBranchFilter,
    initialBranch,
    directoryReady: query.isSuccess,
    resolveBranch,
    branchesLoading: query.isPending,
  };
}
// A historical invoice can outlive its branch. Load the extended directory only
// when an authorized row is absent from the active directory shared with the shell.
export function useHistoryBranchLabels(
  active: ReadonlyMap<string, string>,
  directoryReady: boolean,
  rows: readonly Pick<Branch, 'branch_id'>[] | undefined
) {
  const { canAccessBranch, canRead } = useSalesAccess();
  const missing =
    canRead &&
    directoryReady &&
    rows?.some(
      (row) => canAccessBranch(row.branch_id) && !active.has(row.branch_id)
    );
  const { data } = useAllBranchesQuery(
    { include_inactive: true },
    { enabled: Boolean(missing) }
  );
  return useMemo(() => {
    if (!missing || !data) return active;
    const historic = buildBranchLabelMap(
      data.filter(
        (b) => !active.has(b.branch_id) && canAccessBranch(b.branch_id)
      )
    );
    return new Map([...active, ...historic]);
  }, [active, canAccessBranch, data, missing]);
}
