import { Plus } from 'lucide-react';
import { useEffect, useMemo, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { Button } from '../../../components/ui/Button';
import { PageHeading } from '../../../components/ui/PageHeading';
import { Tabs } from '../../../components/ui/Tabs';
import { BranchesPage, useAllBranchesQuery } from '../../../features/branches';
import { EmployeesPage, type Employee } from '../../../features/employees';
import { useAuth } from '../../../hooks/useAuth';
import { queryErrorFeedback } from '../../../lib/api/errorFormatting';
import { AddStaffWizardModal } from '../components/AddStaffWizardModal';
import { useScopedUsersDirectory } from '../hooks/useUsers';
import type { DirectoryQueryStatus } from '../hooks/useUsersPageState';
import { UsersPage } from './UsersPage';

const PRIMARY_TABS = ['Staff & Access', 'Branches'] as const;
const STAFF_SUB_TABS = ['Employees', 'Login Accounts'] as const;

type PrimaryTab = (typeof PRIMARY_TABS)[number];
type StaffSubTab = (typeof STAFF_SUB_TABS)[number];

/** Unified `Team & Branches` workspace with role-guarded tabs and 2-step staff wizard. */
export function TeamAndBranchesPage() {
  const { runtime, branchScope, branchIds, hasRole, can, isInitializing } =
    useAuth();
  const [searchParams, setSearchParams] = useSearchParams();
  const canManageStaff = hasRole('Admin') && can('user:admin');
  const canWrite = canManageStaff && runtime === 'Cloud';
  const isOrgAdmin = branchScope === 'ALL';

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
    if (isBranches) {
      next.delete('subtab');
    }
    setSearchParams(next, { replace: true });
  };

  const selectSubTab = (label: string) => {
    const next = new URLSearchParams(searchParams);
    next.set('tab', 'staff');
    next.set('subtab', label === 'Login Accounts' ? 'logins' : 'employees');
    setSearchParams(next, { replace: true });
  };

  const openNewStaffWizard = () =>
    setWizardState({ open: true, initialEmployee: null });

  const goToLoginAccounts = () => selectSubTab('Login Accounts');

  return (
    <div className="flex flex-col gap-5">
      <PageHeading
        eyebrow="Management"
        title="Team & Branches"
        description="Manage your pharmacy staff, login accounts, branches, and terminal activation codes."
        actions={
          canWrite && activeTab === 'Staff & Access' ? (
            <Button
              variant="primary"
              leadingIcon={<Plus className="h-4 w-4" aria-hidden="true" />}
              onClick={openNewStaffWizard}
            >
              Add Staff Member
            </Button>
          ) : undefined
        }
      />

      {canManageStaff ? (
        <Tabs
          labels={PRIMARY_TABS}
          activeLabel={activeTab}
          onChange={selectPrimaryTab}
        />
      ) : null}

      {activeTab === 'Branches' || !canManageStaff ? (
        <BranchesPage embedded />
      ) : (
        <div className="flex flex-col gap-4">
          <Tabs
            labels={STAFF_SUB_TABS}
            activeLabel={activeSubTab}
            onChange={selectSubTab}
          />
          {activeSubTab === 'Employees' ? (
            <EmployeesPage
              embedded
              linkedEmployeeIds={linkedEmployeeIds}
              onCreateLogin={(employee) =>
                setWizardState({ open: true, initialEmployee: employee })
              }
              onGoToLoginAccounts={goToLoginAccounts}
            />
          ) : (
            <UsersPage embedded onAddNewStaff={openNewStaffWizard} />
          )}
        </div>
      )}

      {canWrite ? (
        <AddStaffWizardModal
          open={isWizardOpen}
          branches={branchesQuery.data ?? []}
          branchesDirectory={wizardBranchesDirectory}
          isOrgAdmin={isOrgAdmin}
          allowedBranchIds={branchIds}
          initialEmployee={wizardState.initialEmployee}
          onEmployeeAlreadyLinked={handleEmployeeAlreadyLinked}
          onGoToLoginAccounts={goToLoginAccounts}
          onClose={() => setWizardState({ open: false, initialEmployee: null })}
        />
      ) : null}
    </div>
  );
}
