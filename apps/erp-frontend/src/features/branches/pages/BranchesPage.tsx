import { Plus } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Card } from '../../../components/ui/Card';
import { PageHeading } from '../../../components/ui/PageHeading';
import { Pagination } from '../../../components/ui/Pagination';
import { BranchesFilterBar } from '../components/BranchesFilterBar';
import { BranchesPageModals } from '../components/BranchesPageModals';
import { BranchesTable } from '../components/BranchesTable';
import {
  BRANCHES_PAGE_SIZE,
  useBranchesPageState,
} from '../hooks/useBranchesPageState';

export interface BranchesPageProps {
  readonly embedded?: boolean;
  readonly createModalOpen?: boolean;
  readonly onCreateModalClose?: () => void;
}

export function BranchesPage({
  embedded = false,
  createModalOpen,
  onCreateModalClose,
}: BranchesPageProps = {}) {
  const state = useBranchesPageState();
  const { branches, branchesQuery, page, formModalState, tokenModalState } =
    state;

  const hasActiveFilters =
    state.searchTerm.trim().length > 0 || state.statusFilter !== 'active';
  const showPagination =
    !branchesQuery.isLoading &&
    !branchesQuery.isError &&
    branchesQuery.data !== undefined &&
    (branches.length > 0 || page > 1 || state.hasNextPage);
  const isCloudAdmin = state.isAdmin && state.runtime === 'Cloud';
  const isCreateControlled = createModalOpen !== undefined;
  const openAddBranch = () =>
    state.setFormModalState({ open: true, branch: null });
  const closeFormModal = () => {
    state.setFormModalState({ open: false, branch: null });
    onCreateModalClose?.();
  };

  return (
    <div className="flex flex-col gap-6">
      {!embedded ? (
        <PageHeading
          eyebrow="Management"
          title="Branches"
          description="Manage pharmacy branches, status, and one-time device activation codes."
          actions={
            state.canCreateBranch ? (
              <Button
                variant="primary"
                leadingIcon={<Plus className="h-4 w-4" aria-hidden="true" />}
                onClick={openAddBranch}
              >
                Add branch
              </Button>
            ) : undefined
          }
        />
      ) : state.canCreateBranch && !isCreateControlled ? (
        <div className="flex justify-end">
          <Button
            variant="primary"
            leadingIcon={<Plus className="h-4 w-4" aria-hidden="true" />}
            onClick={openAddBranch}
          >
            Add branch
          </Button>
        </div>
      ) : null}

      {state.accessNotice ? (
        <Alert variant="info" title={state.accessNotice.title}>
          {state.accessNotice.body}
        </Alert>
      ) : null}

      <Card>
        <BranchesFilterBar
          hasActiveFilters={hasActiveFilters}
          onResetFilters={state.resetFilters}
          searchTerm={state.searchTerm}
          statusFilter={state.statusFilter}
          onSearchChange={state.handleSearchChange}
          onStatusChange={state.handleStatusChange}
        />
        <BranchesTable
          branches={branches}
          isLoading={branchesQuery.isLoading}
          isUpdating={state.isUpdating}
          errorTitle={state.queryErrorTitle}
          errorMessage={state.queryErrorMessage}
          supportRef={state.querySupportRef}
          isErrorRetryable={state.isQueryErrorRetryable}
          togglingBranchIds={state.togglingBranchIds}
          generatingTokenBranchId={state.generatingTokenBranchId}
          hasActiveFilters={hasActiveFilters}
          canCreateBranch={state.canCreateBranch}
          canToggleBranchStatus={state.canToggleBranchStatus}
          canEditBranch={state.canEditBranch}
          canIssueEnrollmentToken={state.canIssueEnrollmentToken}
          showActionsWhileLoading={
            isCloudAdmin &&
            (state.branchScope === 'ALL' || state.branchIds.length > 0)
          }
          onRetry={() => void branchesQuery.refetch()}
          onResetFilters={state.resetFilters}
          onAddBranch={openAddBranch}
          onEdit={(branch) => state.setFormModalState({ open: true, branch })}
          onToggleActive={state.requestStatusChange}
          onGenerateToken={(branch) =>
            void state.requestEnrollmentToken(branch)
          }
        />
        {showPagination ? (
          <Pagination
            className="border-border border-t px-4 py-3"
            page={page}
            pageSize={state.pageSize || BRANCHES_PAGE_SIZE}
            itemCount={state.totalCount}
            hasNextPage={state.hasNextPage}
            isDisabled={branchesQuery.isPlaceholderData}
            onPageChange={state.handlePageChange}
          />
        ) : null}
      </Card>

      <BranchesPageModals
        isCloudAdmin={isCloudAdmin}
        canCreateBranch={state.canCreateBranch}
        canToggleBranchStatus={state.canToggleBranchStatus}
        canEditBranch={state.canEditBranch}
        canIssueEnrollmentToken={state.canIssueEnrollmentToken}
        formModalOpen={formModalState.open || Boolean(createModalOpen)}
        editingBranch={formModalState.open ? formModalState.branch : null}
        onCloseFormModal={closeFormModal}
        tokenModalState={tokenModalState}
        onRetryToken={(branch) => void state.requestEnrollmentToken(branch)}
        onCloseTokenModal={() =>
          !tokenModalState.isLoading &&
          state.setTokenModalState({
            open: false,
            branch: null,
            tokenData: null,
            isLoading: false,
            errorMessage: null,
          })
        }
        pendingStatusChange={state.pendingStatusChange}
        togglingBranchIds={state.togglingBranchIds}
        statusChangeError={state.statusChangeError}
        onCancelStatusChange={state.cancelStatusChange}
        onConfirmStatusChange={() => void state.confirmStatusChange()}
      />
    </div>
  );
}
