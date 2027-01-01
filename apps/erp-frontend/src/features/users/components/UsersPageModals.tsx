import { StatusConfirmModal } from '../../../components/ui/StatusConfirmModal';
import type { Branch } from '../../../features/branches';
import type { Employee } from '../../../features/employees';
import type { ErrorFeedback } from '../../../lib/api/errorFormatting';
import type { User } from '../../../types/api';
import type {
  DirectoryQueryStatus,
  EmployeeDisplay,
} from '../hooks/useUsersPageState';
import { ResetPasswordModal } from './ResetPasswordModal';
import { RevokeSessionsModal } from './RevokeSessionsModal';
import { UserFormModal } from './UserFormModal';

export interface UsersPageModalsProps {
  readonly canWrite: boolean;
  readonly formModalState: { open: boolean; user: User | null };
  readonly eligibleEmployees: readonly Employee[];
  readonly getEmployeeDisplay: (employeeId: string) => EmployeeDisplay;
  readonly employeesDirectory: DirectoryQueryStatus;
  readonly branches: readonly Branch[];
  readonly branchesDirectory: DirectoryQueryStatus;
  readonly isOrgAdmin: boolean;
  readonly allowedBranchIds: readonly string[];
  readonly onAddNewStaff?: () => void;
  readonly onCloseFormModal: () => void;
  readonly resetPasswordUser: User | null;
  readonly onCloseResetPassword: () => void;
  readonly revokeSessionsUser: User | null;
  readonly onCloseRevokeSessions: () => void;
  readonly pendingStatusChange: { user: User; nextActive: boolean } | null;
  readonly togglingUserIds: readonly string[];
  readonly statusChangeError: ErrorFeedback | null;
  readonly onCancelStatusChange: () => void;
  readonly onConfirmStatusChange: () => void;
}

export function UsersPageModals({
  canWrite,
  formModalState,
  eligibleEmployees,
  getEmployeeDisplay,
  employeesDirectory,
  branches,
  branchesDirectory,
  isOrgAdmin,
  allowedBranchIds,
  onAddNewStaff,
  onCloseFormModal,
  resetPasswordUser,
  onCloseResetPassword,
  revokeSessionsUser,
  onCloseRevokeSessions,
  pendingStatusChange,
  togglingUserIds,
  statusChangeError,
  onCancelStatusChange,
  onConfirmStatusChange,
}: UsersPageModalsProps) {
  return (
    <>
      <UserFormModal
        open={canWrite && formModalState.open}
        user={formModalState.user}
        eligibleEmployees={eligibleEmployees}
        getEmployeeDisplay={getEmployeeDisplay}
        employeesDirectory={employeesDirectory}
        branches={branches}
        branchesDirectory={branchesDirectory}
        isOrgAdmin={isOrgAdmin}
        allowedBranchIds={allowedBranchIds}
        onAddNewStaff={onAddNewStaff}
        onClose={onCloseFormModal}
      />

      {canWrite && resetPasswordUser ? (
        <ResetPasswordModal
          key={resetPasswordUser.user_id}
          user={resetPasswordUser}
          onClose={onCloseResetPassword}
        />
      ) : null}

      {canWrite && revokeSessionsUser ? (
        <RevokeSessionsModal
          key={revokeSessionsUser.user_id}
          user={revokeSessionsUser}
          onClose={onCloseRevokeSessions}
        />
      ) : null}

      <StatusConfirmModal
        open={canWrite && pendingStatusChange !== null}
        mode={pendingStatusChange?.nextActive ? 'restore' : 'deactivate'}
        entityType="user account"
        entityName={pendingStatusChange?.user.username ?? ''}
        description={
          pendingStatusChange?.nextActive
            ? `Restore login access for "${pendingStatusChange.user.username}"?`
            : `Deactivate "${pendingStatusChange?.user.username ?? ''}"? The user will no longer be able to sign in until restored.`
        }
        isPending={
          pendingStatusChange !== null &&
          togglingUserIds.includes(pendingStatusChange.user.user_id)
        }
        error={statusChangeError}
        onCancel={onCancelStatusChange}
        onConfirm={onConfirmStatusChange}
      />
    </>
  );
}
