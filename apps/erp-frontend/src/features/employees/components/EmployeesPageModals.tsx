import { StatusConfirmModal } from '../../../components/ui/StatusConfirmModal';
import type { Branch } from '../../../features/branches';
import type { ErrorFeedback } from '../../../lib/api/errorFormatting';
import type { Employee } from '../../../types/api';
import { EmployeeFormModal } from './EmployeeFormModal';

const DEACTIVATE_WARNING =
  'Deactivating this employee will immediately disable their linked login account and revoke active sessions. Re-activating the employee later will not automatically re-enable login.';

export interface EmployeesPageModalsProps {
  readonly canWrite: boolean;
  readonly formOpen: boolean;
  readonly editingEmployee: Employee | null;
  readonly branches: readonly Branch[];
  readonly isBranchesLoading: boolean;
  readonly isBranchesError: boolean;
  readonly branchesError: ErrorFeedback | null;
  readonly isRetryingBranches: boolean;
  readonly onRetryBranches: () => void;
  readonly onCloseForm: () => void;
  readonly pendingStatusChange: {
    readonly employee: Employee;
    readonly nextActive: boolean;
  } | null;
  readonly isUpdatingStatus: boolean;
  readonly statusChangeError: ErrorFeedback | null;
  readonly onCancelStatusChange: () => void;
  readonly onConfirmStatusChange: () => void;
}

export function EmployeesPageModals({
  canWrite,
  formOpen,
  editingEmployee,
  branches,
  isBranchesLoading,
  isBranchesError,
  branchesError,
  isRetryingBranches,
  onRetryBranches,
  onCloseForm,
  pendingStatusChange,
  isUpdatingStatus,
  statusChangeError,
  onCancelStatusChange,
  onConfirmStatusChange,
}: EmployeesPageModalsProps) {
  return (
    <>
      <EmployeeFormModal
        open={canWrite && formOpen}
        employee={editingEmployee}
        branches={branches}
        isBranchesLoading={isBranchesLoading}
        isBranchesError={isBranchesError}
        branchesError={branchesError}
        isRetryingBranches={isRetryingBranches}
        onRetryBranches={onRetryBranches}
        onClose={onCloseForm}
      />
      <StatusConfirmModal
        open={canWrite && pendingStatusChange !== null}
        mode={pendingStatusChange?.nextActive ? 'restore' : 'deactivate'}
        entityType="employee"
        entityName={pendingStatusChange?.employee.full_name ?? ''}
        description={
          pendingStatusChange?.nextActive
            ? `Restore "${pendingStatusChange.employee.full_name}" to active employee status?`
            : `Deactivate "${pendingStatusChange?.employee.full_name ?? ''}"?`
        }
        warningTitle={
          pendingStatusChange?.nextActive
            ? undefined
            : 'Linked user account impact'
        }
        warningMessage={
          pendingStatusChange?.nextActive ? undefined : DEACTIVATE_WARNING
        }
        isPending={isUpdatingStatus}
        error={statusChangeError}
        onCancel={onCancelStatusChange}
        onConfirm={onConfirmStatusChange}
      />
    </>
  );
}
