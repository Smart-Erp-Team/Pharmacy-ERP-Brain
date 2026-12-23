import { UserPlus } from 'lucide-react';
import { useId } from 'react';
import { Button } from '../../../components/ui/Button';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Modal } from '../../../components/ui/Modal';
import type { Branch } from '../../../features/branches';
import type { Employee } from '../../../features/employees';
import { useAddStaffWizard } from '../hooks/useAddStaffWizard';
import { AddStaffLoginStep } from './AddStaffLoginStep';
import { AddStaffProfileStep } from './AddStaffProfileStep';

export interface AddStaffWizardModalProps {
  readonly open: boolean;
  readonly branches: readonly Branch[];
  readonly isOrgAdmin: boolean;
  readonly allowedBranchIds: readonly string[];
  readonly initialEmployee?: Employee | null;
  readonly onEmployeeAlreadyLinked?: (employeeId: string) => void;
  readonly onGoToLoginAccounts?: () => void;
  readonly onClose: () => void;
}

function AddStaffWizardContent({
  branches,
  isOrgAdmin,
  allowedBranchIds,
  initialEmployee = null,
  onEmployeeAlreadyLinked,
  onGoToLoginAccounts,
  onClose,
}: Omit<AddStaffWizardModalProps, 'open'>) {
  const formId = useId();
  const wizard = useAddStaffWizard({
    branches,
    isOrgAdmin,
    allowedBranchIds,
    initialEmployee,
    onEmployeeAlreadyLinked,
    onClose,
  });

  return (
    <Modal
      open
      size="lg"
      closeDisabled={wizard.isBusy}
      onClose={() => {
        if (!wizard.isBusy) onClose();
      }}
      eyebrow={
        wizard.isStep2 ? 'Step 2 of 2 · Login Access' : 'Step 1 of 2 · Profile'
      }
      title={wizard.isStep2 ? 'Set up login access' : 'Add staff member'}
      icon={<UserPlus className="h-4 w-4" aria-hidden="true" />}
      footer={
        <>
          <Button
            variant="secondary"
            disabled={wizard.isBusy}
            onClick={onClose}
          >
            {wizard.isStep2 && !initialEmployee ? 'Finish later' : 'Cancel'}
          </Button>
          <Button
            type="submit"
            form={formId}
            isLoading={wizard.isBusy}
            disabled={
              wizard.isBusy || (wizard.isStep2 && wizard.alreadyLinkedError)
            }
          >
            {wizard.isStep2
              ? 'Create login'
              : wizard.setupLogin
                ? 'Continue to login'
                : 'Add staff member'}
          </Button>
        </>
      }
    >
      <form
        id={formId}
        onSubmit={(event) => {
          if (wizard.isStep2) {
            void wizard.loginForm.handleSubmit(wizard.onLoginSubmit)(event);
          } else {
            void wizard.profileForm.handleSubmit(wizard.onProfileSubmit)(event);
          }
        }}
        className="flex flex-col gap-4"
        noValidate
      >
        <ErrorAlert
          title={
            wizard.isStep2
              ? 'Could not create login account'
              : 'Could not save staff profile'
          }
          error={wizard.submitError}
        />
        {wizard.isStep2 && wizard.createdTarget ? (
          <AddStaffLoginStep
            form={wizard.loginForm}
            target={wizard.createdTarget}
            branches={branches}
            isOrgAdmin={isOrgAdmin}
            allowedBranchIds={allowedBranchIds}
            disabled={wizard.isBusy}
            alreadyLinkedError={wizard.alreadyLinkedError}
            onGoToLoginAccounts={
              onGoToLoginAccounts
                ? () => {
                    onClose();
                    onGoToLoginAccounts();
                  }
                : undefined
            }
          />
        ) : (
          <AddStaffProfileStep
            form={wizard.profileForm}
            branches={branches}
            isOrgAdmin={isOrgAdmin}
            allowedBranchIds={allowedBranchIds}
            disabled={wizard.isBusy}
            jobTitleEdited={wizard.jobTitleEdited}
            onJobTitleEdited={wizard.onJobTitleEdited}
          />
        )}
      </form>
    </Modal>
  );
}

export function AddStaffWizardModal({
  open,
  ...props
}: AddStaffWizardModalProps) {
  if (!open) return null;
  return (
    <AddStaffWizardContent
      key={props.initialEmployee?.employee_id ?? 'new-staff'}
      {...props}
    />
  );
}
