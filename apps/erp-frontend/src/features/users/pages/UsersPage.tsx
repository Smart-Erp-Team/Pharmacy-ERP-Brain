import { Plus } from 'lucide-react';
import { Button } from '../../../components/ui/Button';
import { Card } from '../../../components/ui/Card';
import { EmptyState } from '../../../components/ui/EmptyState';
import { PageHeading } from '../../../components/ui/PageHeading';
import { Pagination } from '../../../components/ui/Pagination';
import { UsersFilterBar } from '../components/UsersFilterBar';
import { UsersPageBanners } from '../components/UsersPageBanners';
import { UsersPageModals } from '../components/UsersPageModals';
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
    !state.hasClientSearch &&
    (filteredUsers.length > 0 || page > 1 || hasNextPage);
  const openCreateModal = () => {
    if (state.canWrite && state.canQueryUsers)
      state.setFormModalState({ open: true, user: null });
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
                leadingIcon={<Plus className="h-4 w-4" aria-hidden="true" />}
                onClick={openCreateModal}
              >
                Add user
              </Button>
            ) : undefined
          }
        />
      ) : null}
      <UsersPageBanners
        canWrite={state.canWrite}
        isOrgAdmin={state.isOrgAdmin}
        missingEmployeesError={state.missingEmployeesError}
        isRetryingMissingEmployees={state.isRetryingMissingEmployees}
        onRetryMissingEmployees={state.onRetryMissingEmployees}
      />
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
          <div className="border-border text-body-sm text-text-secondary border-t px-4 py-3 tabular-nums">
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
      <UsersPageModals
        canWrite={state.canWrite}
        formModalState={state.formModalState}
        eligibleEmployees={state.eligibleEmployees}
        getEmployeeDisplay={state.getEmployeeDisplay}
        employeesDirectory={state.employeesDirectory}
        branches={state.branches}
        branchesDirectory={state.branchesDirectory}
        isOrgAdmin={state.isOrgAdmin}
        allowedBranchIds={state.allowedBranchIds}
        onAddNewStaff={onAddNewStaff}
        onCloseFormModal={() =>
          state.setFormModalState({ open: false, user: null })
        }
        resetPasswordUser={state.resetPasswordUser}
        onCloseResetPassword={() => state.setResetPasswordUser(null)}
        revokeSessionsUser={state.revokeSessionsUser}
        onCloseRevokeSessions={() => state.setRevokeSessionsUser(null)}
        pendingStatusChange={state.pendingStatusChange}
        togglingUserIds={state.togglingUserIds}
        statusChangeError={state.statusChangeError}
        onCancelStatusChange={state.cancelStatusChange}
        onConfirmStatusChange={() => void state.confirmStatusChange()}
      />
    </div>
  );
}
