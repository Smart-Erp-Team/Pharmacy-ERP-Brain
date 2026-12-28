import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Modal } from '../../../components/ui/Modal';
import type { Branch } from '../../../features/branches';
import type { ErrorFeedback } from '../../../lib/api/errorFormatting';
import type { Employee } from '../../../types/api';
import { useEmployeeForm } from '../hooks/useEmployeeForm';
import { EmployeeDeactivateConfirmModal } from './EmployeeDeactivateConfirmModal';
import { EmployeeFormFields } from './EmployeeFormFields';
export interface EmployeeFormModalProps {
  open: boolean;
  employee: Employee | null;
  branches: readonly Branch[];
  isBranchesLoading: boolean;
  isBranchesError: boolean;
  branchesError?: ErrorFeedback | null;
  isRetryingBranches?: boolean;
  onRetryBranches: () => void;
  onClose: () => void;
}

type EmployeeFormModalContentProps = Omit<EmployeeFormModalProps, 'open'>;

function EmployeeFormModalContent({
  employee,
  branches,
  isBranchesLoading,
  isBranchesError,
  branchesError = null,
  isRetryingBranches = false,
  onRetryBranches,
  onClose,
}: EmployeeFormModalContentProps) {
  const form = useEmployeeForm({
    employee,
    branches,
    isBranchesLoading,
    isBranchesError,
    onClose,
  });

  if (form.isConfirmingDeactivate && employee) {
    return (
      <EmployeeDeactivateConfirmModal
        employee={employee}
        isPending={form.isPending}
        errorMessage={form.submitError}
        onCancel={form.cancelDeactivate}
        onConfirm={() => {
          void form.confirmDeactivate();
        }}
      />
    );
  }

  return (
    <Modal
      size="lg"
      open
      onClose={form.handleClose}
      eyebrow={form.isEdit ? 'Employee register' : 'New employee'}
      title={employee ? `Edit ${employee.full_name}` : 'Add employee'}
      footer={
        <>
          <Button
            variant="secondary"
            onClick={form.handleClose}
            disabled={form.isPending}
          >
            Cancel
          </Button>
          <Button
            type="submit"
            form={form.formId}
            disabled={form.isPending || (form.isEdit && !form.isDirty)}
            isLoading={form.isPending}
          >
            {form.isEdit ? 'Save changes' : 'Create employee'}
          </Button>
        </>
      }
    >
      <form
        id={form.formId}
        onSubmit={form.handleFormSubmit}
        className="flex flex-col gap-4"
        noValidate
      >
        <ErrorAlert
          title={form.submitError?.title ?? 'Could not save employee'}
          error={form.submitError}
        />

        {isBranchesError ? (
          <Alert
            variant="warning"
            title={branchesError?.title ?? 'Branches unavailable'}
            supportRef={branchesError?.supportRef}
          >
            <div className="flex items-center justify-between gap-3">
              <span>
                {branchesError?.message ??
                  'Home branch options could not be loaded.'}
              </span>
              {branchesError?.isRetryable !== false ? (
                <Button
                  variant="secondary"
                  onClick={onRetryBranches}
                  disabled={isRetryingBranches}
                  isLoading={isRetryingBranches}
                >
                  Retry
                </Button>
              ) : null}
            </div>
          </Alert>
        ) : null}

        <EmployeeFormFields
          isEdit={form.isEdit}
          canEditBranch={form.canEditBranch}
          isBranchDisabled={form.isBranchDisabled}
          branchOptions={form.branchOptions}
          initialIsActive={employee?.is_active ?? true}
          protectionReason={form.protectionReason}
          disabled={form.isPending}
          register={form.register}
          control={form.control}
          errors={form.errors}
        />
      </form>
    </Modal>
  );
}

export function EmployeeFormModal({
  open,
  employee,
  branches,
  isBranchesLoading,
  isBranchesError,
  branchesError,
  isRetryingBranches = false,
  onRetryBranches,
  onClose,
}: EmployeeFormModalProps) {
  if (!open) {
    return null;
  }

  return (
    <EmployeeFormModalContent
      key={employee?.employee_id ?? 'new'}
      employee={employee}
      branches={branches}
      isBranchesLoading={isBranchesLoading}
      isBranchesError={isBranchesError}
      branchesError={branchesError}
      isRetryingBranches={isRetryingBranches}
      onRetryBranches={onRetryBranches}
      onClose={onClose}
    />
  );
}
