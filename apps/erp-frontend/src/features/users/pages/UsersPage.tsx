import { Plus } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Card } from '../../../components/ui/Card';
import { EmptyState } from '../../../components/ui/EmptyState';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { PageHeading } from '../../../components/ui/PageHeading';
import { Pagination } from '../../../components/ui/Pagination';
import { StatusConfirmModal } from '../../../components/ui/StatusConfirmModal';
import { ResetPasswordModal } from '../components/ResetPasswordModal';
import { RevokeSessionsModal } from '../components/RevokeSessionsModal';
import { UserFormModal } from '../components/UserFormModal';
import { UsersFilterBar } from '../components/UsersFilterBar';
import { UsersTable } from '../components/UsersTable';
import { useUsersPageState } from '../hooks/useUsersPageState';

export interface UsersPageProps {
  readonly embedded?: boolean;
  readonly onAddNewStaff?: () => void;
}

export function UsersPage({
  embedded = false,
  onAddNewStaff,
}: UsersPageProps = {}) {
  const state = useUsersPageState();
  const { usersQuery, filteredUsers, page, pageSize, totalCount, hasNextPage } =
    state;

  const showPagination =
    state.canQueryUsers &&
    !usersQuery.isLoading &&
    !usersQuery.isError &&
    !state.usesClientWindow &&
    (filteredUsers.length > 0 || page > 1 || hasNextPage);

  const openCreateModal = () => {
    if (state.canWrite && state.canQueryUsers) {
      state.setFormModalState({ open: true, user: null });
    }
  };

  return (
    <div className="flex flex-col gap-6">
      {!embedded ? (
        <PageHeading
          eyebrow="Management"
          title="User Accounts"
          description="Manage user accounts, roles, branch access scope, and session security."
          actions={
            state.canWrite ? (
              <Button
                variant="primary"
                leadingIcon={<Plus className="h-4 w-4" />}
                onClick={openCreateModal}
              >
                Add user
              </Button>
            ) : undefined
          }
        />
      ) : null}
      {!state.canWrite ? (
        <Alert variant="info" title="Read-only mode">
          User account changes require the Cloud deployment.
        </Alert>
      ) : !state.isOrgAdmin ? (
        <Alert variant="info" title="Assigned branch administration">
          You can manage Pharmacist and Cashier accounts within your assigned
          branches. Admin and organization-wide (ALL) accounts are read-only.
        </Alert>
      ) : null}
      {state.missingEmployeesError ? (
        <ErrorAlert
          title={
            state.missingEmployeesError.title ??
            'Some employee details could not be loaded'
          }
          error={state.missingEmployeesError}
          isRetrying={state.isRetryingMissingEmployees}
          onRetry={
            state.missingEmployeesError.isRetryable === false
              ? undefined
              : state.onRetryMissingEmployees
          }
        />
      ) : null}
      <Card>
        <UsersFilterBar
          hasActiveFilters={state.hasActiveFilters}
          onResetFilters={state.resetFilters}
          searchTerm={state.searchTerm}
          branchFilter={state.branchFilter}
          roleFilter={state.roleFilter}
          statusFilter={state.statusFilter}
          branches={state.branches}
          isBranchesLoading={state.branchesDirectory.isLoading}
          isBranchesError={state.branchesDirectory.isError}
          isOrgAdmin={state.isOrgAdmin}
          allowedBranchIds={state.allowedBranchIds}
          onSearchChange={state.handleSearchChange}
          onBranchChange={state.handleBranchChange}
          onRoleChange={state.handleRoleChange}
          onStatusChange={state.handleStatusChange}
        />
        {!state.canQueryUsers ? (
          <div className="p-6">
            <EmptyState
              title="No assigned branches"
              description="Your administrator account has no assigned branches yet. Contact an organization-wide Admin to assign branch access before managing user accounts."
            />
          </div>
        ) : (
          <UsersTable
            users={filteredUsers}
            currentUserId={state.currentUserId}
            canWrite={state.canWrite}
            canManageUser={state.canManageUser}
            hasInactiveAssignedBranch={state.hasInactiveAssignedBranch}
            getEmployeeDisplay={state.getEmployeeDisplay}
            getBranchAccessDisplay={state.getBranchAccessDisplay}
            referenceNowMs={state.referenceNowMs}
            isLoading={usersQuery.isLoading}
            isUpdating={state.isUpdating}
            isRetrying={usersQuery.isFetching}
            queryError={state.queryError}
            togglingUserIds={state.togglingUserIds}
            hasActiveFilters={state.hasActiveFilters}
            onRetry={() => void usersQuery.refetch()}
            onResetFilters={state.resetFilters}
            onAddUser={openCreateModal}
            onEdit={state.handleOpenEdit}
            onResetPassword={state.handleOpenResetPassword}
            onRevokeSessions={state.handleOpenRevokeSessions}
            onToggleActive={state.requestStatusChange}
          />
        )}

        {state.hasClientSearch &&
        !usersQuery.isLoading &&
        !usersQuery.isError ? (
          <div className="border-border text-body-sm text-text-secondary border-t px-4 py-2">
            {hasNextPage
              ? `Showing ${filteredUsers.length} matching accounts from the first ${pageSize}. Refine your search or filter by branch.`
              : `Showing ${filteredUsers.length} matching ${filteredUsers.length === 1 ? 'account' : 'accounts'}.`}
          </div>
        ) : null}

        {showPagination ? (
          <Pagination
            className="border-border border-t px-4 py-3"
            page={page}
            pageSize={pageSize}
            itemCount={totalCount}
            hasNextPage={hasNextPage}
            isDisabled={usersQuery.isPlaceholderData}
            onPageChange={state.handlePageChange}
          />
        ) : null}
      </Card>

      <UserFormModal
        open={state.canWrite && state.formModalState.open}
        user={state.formModalState.user}
        eligibleEmployees={state.eligibleEmployees}
        getEmployeeDisplay={state.getEmployeeDisplay}
        employeesDirectory={state.employeesDirectory}
        branches={state.branches}
        branchesDirectory={state.branchesDirectory}
        isOrgAdmin={state.isOrgAdmin}
        allowedBranchIds={state.allowedBranchIds}
        onAddNewStaff={onAddNewStaff}
        onClose={() => state.setFormModalState({ open: false, user: null })}
      />

      {state.canWrite && state.resetPasswordUser ? (
        <ResetPasswordModal
          key={state.resetPasswordUser.user_id}
          user={state.resetPasswordUser}
          onClose={() => state.setResetPasswordUser(null)}
        />
      ) : null}

      {state.canWrite && state.revokeSessionsUser ? (
        <RevokeSessionsModal
          key={state.revokeSessionsUser.user_id}
          user={state.revokeSessionsUser}
          onClose={() => state.setRevokeSessionsUser(null)}
        />
      ) : null}

      <StatusConfirmModal
        open={state.canWrite && state.pendingStatusChange !== null}
        mode={state.pendingStatusChange?.nextActive ? 'restore' : 'deactivate'}
        entityType="user account"
        entityName={state.pendingStatusChange?.user.username ?? ''}
        description={
          state.pendingStatusChange?.nextActive
            ? `Restore login access for "${state.pendingStatusChange.user.username}"?`
            : `Deactivate "${state.pendingStatusChange?.user.username ?? ''}"? The user will no longer be able to sign in until restored.`
        }
        isPending={
          state.pendingStatusChange !== null &&
          state.togglingUserIds.includes(state.pendingStatusChange.user.user_id)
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
