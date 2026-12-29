import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { type ErrorFeedback } from '../../../lib/api/errorFormatting';
import { TriangleAlert } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Modal } from '../../../components/ui/Modal';
import type { Employee } from '../../../types/api';

export interface EmployeeDeactivateConfirmModalProps {
  employee: Employee | null;
  isPending: boolean;
  errorMessage: ErrorFeedback | null;
  onCancel: () => void;
  onConfirm: () => void;
}

export function EmployeeDeactivateConfirmModal({
  employee,
  isPending,
  errorMessage,
  onCancel,
  onConfirm,
}: EmployeeDeactivateConfirmModalProps) {
  if (!employee) {
    return null;
  }

  const handleClose = () => {
    if (!isPending) {
      onCancel();
    }
  };

  return (
    <Modal
      size="sm"
      open
      closeDisabled={isPending}
      onClose={handleClose}
      eyebrow="Confirm deactivation"
      title={`Deactivate ${employee.full_name}`}
      icon={<TriangleAlert className="h-4 w-4" aria-hidden="true" />}
      footer={
        <>
          <Button
            variant="secondary"
            onClick={handleClose}
            disabled={isPending}
          >
            Cancel
          </Button>
          <Button
            variant="danger"
            onClick={onConfirm}
            disabled={isPending}
            isLoading={isPending}
          >
            Deactivate employee
          </Button>
        </>
      }
    >
      <div className="flex flex-col gap-4">
        <ErrorAlert
          title={errorMessage?.title ?? 'Could not deactivate employee'}
          error={errorMessage}
        />

        <Alert variant="warning" title="Linked user account impact">
          Deactivating this employee will immediately disable their linked login
          account and revoke active sessions. Re-activating the employee later
          will not automatically re-enable login.
        </Alert>
      </div>
    </Modal>
  );
}
