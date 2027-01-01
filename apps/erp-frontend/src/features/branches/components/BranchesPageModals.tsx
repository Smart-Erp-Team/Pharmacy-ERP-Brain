import { StatusConfirmModal } from '../../../components/ui/StatusConfirmModal';
import type { Branch, EnrollmentToken } from '../../../types/api';
import type { ErrorFeedback } from '../../../lib/api/errorFormatting';
import { BranchFormModal } from './BranchFormModal';
import { EnrollmentTokenModal } from './EnrollmentTokenModal';

export interface BranchesPageModalsProps {
  readonly isCloudAdmin: boolean;
  readonly canCreateBranch: boolean;
  readonly canToggleBranchStatus: boolean;
  readonly canEditBranch: (branchId: string) => boolean;
  readonly canIssueEnrollmentToken: (branchId: string) => boolean;
  readonly formModalOpen: boolean;
  readonly editingBranch: Branch | null;
  readonly onCloseFormModal: () => void;
  readonly tokenModalState: {
    open: boolean;
    branch: Branch | null;
    tokenData: EnrollmentToken | null;
    isLoading: boolean;
    errorTitle?: string;
    errorMessage: string | null;
    isErrorRetryable?: boolean;
    supportRef?: string;
  };
  readonly onRetryToken: (branch: Branch) => void;
  readonly onCloseTokenModal: () => void;
  readonly pendingStatusChange: { branch: Branch; nextActive: boolean } | null;
  readonly togglingBranchIds: readonly string[];
  readonly statusChangeError: ErrorFeedback | null;
  readonly onCancelStatusChange: () => void;
  readonly onConfirmStatusChange: () => void;
}

export function BranchesPageModals({
  isCloudAdmin,
  canCreateBranch,
  canToggleBranchStatus,
  canEditBranch,
  canIssueEnrollmentToken,
  formModalOpen,
  editingBranch,
  onCloseFormModal,
  tokenModalState,
  onRetryToken,
  onCloseTokenModal,
  pendingStatusChange,
  togglingBranchIds,
  statusChangeError,
  onCancelStatusChange,
  onConfirmStatusChange,
}: BranchesPageModalsProps) {
  return (
    <>
      <BranchFormModal
        open={
          isCloudAdmin &&
          formModalOpen &&
          (editingBranch
            ? canEditBranch(editingBranch.branch_id)
            : canCreateBranch)
        }
        branch={editingBranch}
        canToggleStatus={canToggleBranchStatus}
        onClose={onCloseFormModal}
      />

      <EnrollmentTokenModal
        open={
          isCloudAdmin &&
          tokenModalState.open &&
          !!tokenModalState.branch &&
          canIssueEnrollmentToken(tokenModalState.branch.branch_id)
        }
        branch={tokenModalState.branch}
        tokenData={tokenModalState.tokenData}
        isLoading={tokenModalState.isLoading}
        errorTitle={tokenModalState.errorTitle}
        errorMessage={tokenModalState.errorMessage}
        isErrorRetryable={tokenModalState.isErrorRetryable}
        supportRef={tokenModalState.supportRef}
        onRetry={() => {
          if (tokenModalState.branch) onRetryToken(tokenModalState.branch);
        }}
        onClose={onCloseTokenModal}
      />

      <StatusConfirmModal
        open={canToggleBranchStatus && pendingStatusChange !== null}
        mode={pendingStatusChange?.nextActive ? 'restore' : 'deactivate'}
        entityType="branch"
        entityName={pendingStatusChange?.branch.name ?? ''}
        description={
          pendingStatusChange?.nextActive
            ? `Restore "${pendingStatusChange.branch.name}" to active status so devices and staff can operate under it again?`
            : `Deactivate "${pendingStatusChange?.branch.name ?? ''}"? Historical records remain intact, and new device activation codes cannot be issued while inactive.`
        }
        isPending={
          pendingStatusChange !== null &&
          togglingBranchIds.includes(pendingStatusChange.branch.branch_id)
        }
        error={statusChangeError}
        onCancel={onCancelStatusChange}
        onConfirm={onConfirmStatusChange}
      />
    </>
  );
}
