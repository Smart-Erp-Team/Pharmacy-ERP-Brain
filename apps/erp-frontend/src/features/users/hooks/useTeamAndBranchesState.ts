import { useEffect, useMemo, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { useAllBranchesQuery } from '../../../features/branches';
import type { Employee } from '../../../features/employees';
import { useAuth } from '../../../hooks/useAuth';
import { queryErrorFeedback } from '../../../lib/api/errorFormatting';
import { useScopedUsersDirectory } from './useUsers';
import type { DirectoryQueryStatus } from './useUsersPageState';

export const PRIMARY_TABS = ['Staff & Access', 'Branches'] as const;
export const STAFF_SUB_TABS = ['Employees', 'Login Accounts'] as const;

export type PrimaryTab = (typeof PRIMARY_TABS)[number];
export type StaffSubTab = (typeof STAFF_SUB_TABS)[number];

export function useTeamAndBranchesState() {
  const { runtime, branchScope, branchIds, hasRole, can, isInitializing } =
    useAuth();
  const [searchParams, setSearchParams] = useSearchParams();
  const canManageStaff = hasRole('Admin') && can('user:admin');
  const canWrite = canManageStaff && runtime === 'Cloud';
  const isOrgAdmin = branchScope === 'ALL';
  const canCreateBranch = hasRole('Admin') && isOrgAdmin && runtime === 'Cloud';

  const tabParam = searchParams.get('tab');
  const subTabParam = searchParams.get('subtab');
  const activeTab: PrimaryTab = !canManageStaff
    ? 'Branches'
    : tabParam === 'branches'
      ? 'Branches'
      : 'Staff & Access';
  const activeSubTab: StaffSubTab =
    subTabParam === 'logins' ? 'Login Accounts' : 'Employees';

  const hasAddStaffAction = searchParams.get('action') === 'add-staff';
  const [wizardState, setWizardState] = useState<{
    open: boolean;
    initialEmployee: Employee | null;
  }>({ open: false, initialEmployee: null });
  const [addBranchOpen, setAddBranchOpen] = useState(false);
  const isWizardOpen =
    wizardState.open || (!isInitializing && canWrite && hasAddStaffAction);

  const branchesQuery = useAllBranchesQuery(
    { include_inactive: true },
    { enabled: isWizardOpen && canWrite }
  );
  const wizardBranchesDirectory: DirectoryQueryStatus = {
    isLoading:
      branchesQuery.isPending ||
      (branchesQuery.isError && branchesQuery.isFetching),
    isError: branchesQuery.isError,
    isRetrying: branchesQuery.isFetching,
    errorFeedback: branchesQuery.isError
      ? queryErrorFeedback(branchesQuery.error, {
          fallbackTitle: 'Branches unavailable',
          fallbackMessage: 'Branch options could not be loaded.',
        })
      : null,
    onRetry: () => {
      void branchesQuery.refetch();
    },
  };

  const usersDirectoryEnabled =
    canManageStaff &&
    runtime === 'Cloud' &&
    activeTab === 'Staff & Access' &&
    activeSubTab === 'Employees' &&
    (isOrgAdmin || branchIds.length > 0);
  const usersQuery = useScopedUsersDirectory(
    isOrgAdmin ? null : branchIds,
    usersDirectoryEnabled
  );
  const [discoveredLinkedIds, setDiscoveredLinkedIds] = useState<
    ReadonlySet<string>
  >(() => new Set());
  const linkedEmployeeIds = useMemo(() => {
    const ids = new Set(discoveredLinkedIds);
    for (const user of usersQuery.data ?? []) {
      ids.add(user.employee_id);
    }
    return ids;
  }, [discoveredLinkedIds, usersQuery.data]);

  const handleEmployeeAlreadyLinked = (employeeId: string) => {
    setDiscoveredLinkedIds((prev) => {
      if (prev.has(employeeId)) return prev;
      const next = new Set(prev);
      next.add(employeeId);
      return next;
    });
  };

  useEffect(() => {
    if (isInitializing || !hasAddStaffAction) return;
    const timer = window.setTimeout(() => {
      if (canWrite) {
        setWizardState((current) =>
          current.open ? current : { open: true, initialEmployee: null }
        );
      }
      const next = new URLSearchParams(searchParams);
      next.delete('action');
      setSearchParams(next, { replace: true });
    }, 0);
    return () => window.clearTimeout(timer);
  }, [
    canWrite,
    hasAddStaffAction,
    isInitializing,
    searchParams,
    setSearchParams,
  ]);

  const selectPrimaryTab = (label: string) => {
    const next = new URLSearchParams(searchParams);
    const isBranches = label === 'Branches';
    next.set('tab', isBranches ? 'branches' : 'staff');
    if (isBranches) next.delete('subtab');
    setSearchParams(next, { replace: true });
  };

  const selectSubTab = (label: string) => {
    const next = new URLSearchParams(searchParams);
    next.set('tab', 'staff');
    next.set('subtab', label === 'Login Accounts' ? 'logins' : 'employees');
    setSearchParams(next, { replace: true });
  };

  return {
    canManageStaff,
    canWrite,
    isOrgAdmin,
    canCreateBranch,
    branchIds,
    activeTab,
    activeSubTab,
    wizardState,
    setWizardState,
    isWizardOpen,
    addBranchOpen,
    setAddBranchOpen,
    branches: branchesQuery.data ?? [],
    wizardBranchesDirectory,
    linkedEmployeeIds,
    handleEmployeeAlreadyLinked,
    selectPrimaryTab,
    selectSubTab,
    openNewStaffWizard: () =>
      setWizardState({ open: true, initialEmployee: null }),
    goToLoginAccounts: () => selectSubTab('Login Accounts'),
  };
}
