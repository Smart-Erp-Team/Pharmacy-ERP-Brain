import { UserPlus } from 'lucide-react';
import { type FormEvent, useId } from 'react';
import { Button } from '../../../components/ui/Button';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Modal } from '../../../components/ui/Modal';
import type { Branch } from '../../../features/branches';
import type { Employee } from '../../../features/employees';
import { useAddStaffWizard } from '../hooks/useAddStaffWizard';
import type { DirectoryQueryStatus } from '../hooks/useUsersPageState';
import { AddStaffLoginStep } from './AddStaffLoginStep';
import { AddStaffProfileStep } from './AddStaffProfileStep';
import { AddStaffStepIndicator } from './AddStaffStepIndicator';
import { UserDirectoryAlerts } from './UserDirectoryAlerts';

export interface AddStaffWizardModalProps {
  readonly open: boolean;
  readonly branches: readonly Branch[];
  readonly branchesDirectory?: DirectoryQueryStatus;
  readonly isOrgAdmin: boolean;
  readonly allowedBranchIds: readonly string[];
  readonly initialEmployee?: Employee | null;
  readonly onEmployeeAlreadyLinked?: (employeeId: string) => void;
  readonly onGoToLoginAccounts?: () => void;
  readonly onClose: () => void;
}

function AddStaffWizardContent(props: Omit<AddStaffWizardModalProps, 'open'>) {
  const { branches, branchesDirectory, isOrgAdmin, allowedBranchIds } = props;
  const { initialEmployee = null, onGoToLoginAccounts, onClose } = props;
  const formId = useId();
  const wizard = useAddStaffWizard({
    branches,
    isOrgAdmin,
    allowedBranchIds,
    initialEmployee,
    onEmployeeAlreadyLinked: props.onEmployeeAlreadyLinked,
    onClose,
  });
  const handleGoToLogins = onGoToLoginAccounts
    ? () => {
        onClose();
        onGoToLoginAccounts();
      }
    : undefined;
  const submitLabel = wizard.isStep2
    ? 'Create login'
    : wizard.setupLogin
      ? 'Continue to login'
      : 'Add staff member';
  const errorTitle =
    wizard.submitError?.title ??
    (wizard.isStep2
      ? 'Could not create login account'
      : 'Could not save staff profile');
  const handleFormSubmit = (event: FormEvent<HTMLFormElement>) =>
    void (wizard.isStep2
      ? wizard.loginForm.handleSubmit(wizard.onLoginSubmit)(event)
      : wizard.profileForm.handleSubmit(wizard.onProfileSubmit)(event));

  return (
    <Modal
      open
      size="lg"
      closeDisabled={wizard.isBusy}
      onClose={wizard.handleClose}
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
            onClick={wizard.handleClose}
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
            {submitLabel}
          </Button>
        </>
      }
    >
      <form
        id={formId}
        onSubmit={handleFormSubmit}
        className="flex flex-col gap-4"
        noValidate
      >
        <AddStaffStepIndicator isStep2={wizard.isStep2} />
        <ErrorAlert title={errorTitle} error={wizard.submitError} />
        {!wizard.isStep2 && branchesDirectory ? (
          <UserDirectoryAlerts branchesDirectory={branchesDirectory} />
        ) : null}
        {wizard.isStep2 && wizard.createdTarget ? (
          <AddStaffLoginStep
            form={wizard.loginForm}
            target={wizard.createdTarget}
            branches={branches}
            isOrgAdmin={isOrgAdmin}
            allowedBranchIds={allowedBranchIds}
            disabled={wizard.isBusy}
            employeeJustCreated={wizard.employeeJustCreated}
            alreadyLinkedError={wizard.alreadyLinkedError}
            onGoToLoginAccounts={handleGoToLogins}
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
