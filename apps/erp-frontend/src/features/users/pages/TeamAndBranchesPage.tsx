import { Plus } from 'lucide-react';
import { Button } from '../../../components/ui/Button';
import { PageHeading } from '../../../components/ui/PageHeading';
import { Tabs } from '../../../components/ui/Tabs';
import { BranchesPage } from '../../../features/branches';
import { EmployeesPage } from '../../../features/employees';
import { AddStaffWizardModal } from '../components/AddStaffWizardModal';
import {
  PRIMARY_TABS,
  STAFF_SUB_TABS,
  useTeamAndBranchesState,
} from '../hooks/useTeamAndBranchesState';
import { UsersPage } from './UsersPage';

/** Unified `Team & Branches` workspace with role-guarded tabs and 2-step staff wizard. */
export function TeamAndBranchesPage() {
  const state = useTeamAndBranchesState();
  const isBranchesTab = state.activeTab === 'Branches' || !state.canManageStaff;

  const headingAction = isBranchesTab ? (
    state.canCreateBranch ? (
      <Button
        variant="primary"
        leadingIcon={<Plus className="h-4 w-4" aria-hidden="true" />}
        onClick={() => state.setAddBranchOpen(true)}
      >
        Add branch
      </Button>
    ) : undefined
  ) : state.canWrite ? (
    <Button
      variant="primary"
      leadingIcon={<Plus className="h-4 w-4" aria-hidden="true" />}
      onClick={state.openNewStaffWizard}
    >
      Add Staff Member
    </Button>
  ) : undefined;

  return (
    <div className="flex flex-col gap-5">
      <PageHeading
        title="Team & Branches"
        description="Manage your pharmacy staff, login accounts, branches, and terminal activation codes."
        actions={headingAction}
      />

      {state.canManageStaff ? (
        <Tabs
          variant="underline"
          labels={PRIMARY_TABS}
          activeLabel={state.activeTab}
          onChange={state.selectPrimaryTab}
        />
      ) : null}

      {isBranchesTab ? (
        <BranchesPage
          embedded
          createModalOpen={state.addBranchOpen}
          onCreateModalClose={() => state.setAddBranchOpen(false)}
        />
      ) : (
        <div className="flex flex-col gap-4">
          <Tabs
            labels={STAFF_SUB_TABS}
            activeLabel={state.activeSubTab}
            onChange={state.selectSubTab}
          />
          {state.activeSubTab === 'Employees' ? (
            <EmployeesPage
              embedded
              linkedEmployeeIds={state.linkedEmployeeIds}
              onCreateLogin={(employee) =>
                state.setWizardState({ open: true, initialEmployee: employee })
              }
              onGoToLoginAccounts={state.goToLoginAccounts}
            />
          ) : (
            <UsersPage embedded onAddNewStaff={state.openNewStaffWizard} />
          )}
        </div>
      )}

      {state.canWrite ? (
        <AddStaffWizardModal
          open={state.isWizardOpen}
          branches={state.branches}
          branchesDirectory={state.wizardBranchesDirectory}
          isOrgAdmin={state.isOrgAdmin}
          allowedBranchIds={state.branchIds}
          initialEmployee={state.wizardState.initialEmployee}
          onEmployeeAlreadyLinked={state.handleEmployeeAlreadyLinked}
          onGoToLoginAccounts={state.goToLoginAccounts}
          onClose={() =>
            state.setWizardState({ open: false, initialEmployee: null })
          }
        />
      ) : null}
    </div>
  );
}
