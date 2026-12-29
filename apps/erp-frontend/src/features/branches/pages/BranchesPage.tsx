import { Plus } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Card } from '../../../components/ui/Card';
import { PageHeading } from '../../../components/ui/PageHeading';
import { Pagination } from '../../../components/ui/Pagination';
import { StatusConfirmModal } from '../../../components/ui/StatusConfirmModal';
import { BranchFormModal } from '../components/BranchFormModal';
import { BranchesFilterBar } from '../components/BranchesFilterBar';
import { BranchesTable } from '../components/BranchesTable';
import { EnrollmentTokenModal } from '../components/EnrollmentTokenModal';
import {
  BRANCHES_PAGE_SIZE,
  useBranchesPageState,
} from '../hooks/useBranchesPageState';

export interface BranchesPageProps {
  readonly embedded?: boolean;
}

export function BranchesPage({ embedded = false }: BranchesPageProps = {}) {
  const state = useBranchesPageState();
  const { branches, branchesQuery, page, formModalState, tokenModalState } =
    state;

  const hasActiveFilters =
    state.searchTerm.trim().length > 0 || state.statusFilter !== 'active';
  const pageData = branchesQuery.data;
  const hasNextPage = state.hasNextPage;
  const showPagination =
    !branchesQuery.isLoading &&
    !branchesQuery.isError &&
    pageData !== undefined &&
    (branches.length > 0 || page > 1 || hasNextPage);
  const isCloudAdmin = state.isAdmin && state.runtime === 'Cloud';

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
                leadingIcon={<Plus className="h-4 w-4" />}
                onClick={() =>
                  state.setFormModalState({ open: true, branch: null })
                }
              >
                Add branch
              </Button>
            ) : undefined
          }
        />
      ) : state.canCreateBranch ? (
        <div className="flex justify-end">
          <Button
            variant="primary"
            leadingIcon={<Plus className="h-4 w-4" />}
            onClick={() =>
              state.setFormModalState({ open: true, branch: null })
            }
          >
            Add branch
          </Button>
          <StatusConfirmModal
            open={
              state.canToggleBranchStatus && state.pendingStatusChange !== null
            }
            mode={
              state.pendingStatusChange?.nextActive ? 'restore' : 'deactivate'
            }
            entityType="branch"
            entityName={state.pendingStatusChange?.branch.name ?? ''}
            description={
              state.pendingStatusChange?.nextActive
                ? `Restore "${state.pendingStatusChange.branch.name}" to active status so devices and staff can operate under it again?`
                : `Deactivate "${state.pendingStatusChange?.branch.name ?? ''}"? Historical records remain intact, and new device activation codes cannot be issued while inactive.`
            }
            isPending={
              state.pendingStatusChange !== null &&
              state.togglingBranchIds.includes(
                state.pendingStatusChange.branch.branch_id
              )
            }
            error={state.statusChangeError}
            onCancel={state.cancelStatusChange}
            onConfirm={() => {
              void state.confirmStatusChange();
            }}
          />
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
          onRetry={() => {
            void branchesQuery.refetch();
          }}
          onResetFilters={state.resetFilters}
          onAddBranch={() =>
            state.setFormModalState({ open: true, branch: null })
          }
          onEdit={(branch) => state.setFormModalState({ open: true, branch })}
          onToggleActive={state.requestStatusChange}
          onGenerateToken={(branch) => {
            void state.requestEnrollmentToken(branch);
          }}
        />

        {showPagination ? (
          <Pagination
            className="border-border border-t px-4 py-3"
            page={page}
            pageSize={state.pageSize || BRANCHES_PAGE_SIZE}
            itemCount={state.totalCount}
            hasNextPage={hasNextPage}
            isDisabled={branchesQuery.isPlaceholderData}
            onPageChange={state.handlePageChange}
          />
        ) : null}
      </Card>

      <BranchFormModal
        open={
          isCloudAdmin &&
          formModalState.open &&
          (formModalState.branch
            ? state.canEditBranch(formModalState.branch.branch_id)
            : state.canCreateBranch)
        }
        branch={formModalState.branch}
        canToggleStatus={state.canToggleBranchStatus}
        onClose={() => state.setFormModalState({ open: false, branch: null })}
      />

      <EnrollmentTokenModal
        open={
          isCloudAdmin &&
          tokenModalState.open &&
          !!tokenModalState.branch &&
          state.canIssueEnrollmentToken(tokenModalState.branch.branch_id)
        }
        branch={tokenModalState.branch}
        tokenData={tokenModalState.tokenData}
        isLoading={tokenModalState.isLoading}
        errorTitle={tokenModalState.errorTitle}
        errorMessage={tokenModalState.errorMessage}
        isErrorRetryable={tokenModalState.isErrorRetryable}
        supportRef={tokenModalState.supportRef}
        onRetry={() =>
          tokenModalState.branch &&
          void state.requestEnrollmentToken(tokenModalState.branch)
        }
        onClose={() =>
          !tokenModalState.isLoading &&
          state.setTokenModalState({
            open: false,
            branch: null,
            tokenData: null,
            isLoading: false,
            errorMessage: null,
          })
        }
      />
      <StatusConfirmModal
        open={state.canToggleBranchStatus && state.pendingStatusChange !== null}
        mode={state.pendingStatusChange?.nextActive ? 'restore' : 'deactivate'}
        entityType="branch"
        entityName={state.pendingStatusChange?.branch.name ?? ''}
        description={
          state.pendingStatusChange?.nextActive
            ? `Restore "${state.pendingStatusChange.branch.name}" to active status so devices and staff can operate under it again?`
            : `Deactivate "${state.pendingStatusChange?.branch.name ?? ''}"? Historical records remain intact, and new device activation codes cannot be issued while inactive.`
        }
        isPending={
          state.pendingStatusChange !== null &&
          state.togglingBranchIds.includes(
            state.pendingStatusChange.branch.branch_id
          )
        }
        error={state.statusChangeError}
        onCancel={state.cancelStatusChange}
        onConfirm={() => {
          void state.confirmStatusChange();
        }}
      />
    </div>
  );
}
