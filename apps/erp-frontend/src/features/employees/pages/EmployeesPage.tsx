import { Plus } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Card } from '../../../components/ui/Card';
import { PageHeading } from '../../../components/ui/PageHeading';
import { Pagination } from '../../../components/ui/Pagination';
import { StatusConfirmModal } from '../../../components/ui/StatusConfirmModal';
import { EmployeeFormModal } from '../components/EmployeeFormModal';
import { EmployeesFilterBar } from '../components/EmployeesFilterBar';
import { EmployeesTable } from '../components/EmployeesTable';
import { useEmployeesPageState } from '../hooks/useEmployeesPageState';
import type { Employee } from '../../../types/api';

export interface EmployeesPageProps {
  readonly embedded?: boolean;
  readonly linkedEmployeeIds?: ReadonlySet<string>;
  readonly onCreateLogin?: (employee: Employee) => void;
  readonly onGoToLoginAccounts?: () => void;
}

export function EmployeesPage({
  embedded = false,
  linkedEmployeeIds,
  onCreateLogin,
  onGoToLoginAccounts,
}: EmployeesPageProps = {}) {
  const state = useEmployeesPageState({ onGoToLoginAccounts });
  const hasActiveFilters =
    state.searchTerm.trim().length > 0 ||
    state.branchFilter !== '' ||
    state.statusFilter !== 'active';
  const showPagination =
    !state.employeesQuery.isPending &&
    !state.employeesQuery.isError &&
    (state.employees.length > 0 || state.page > 1 || state.hasNextPage);
  const isBranchesLoading =
    state.branchesQuery.isPending ||
    (state.branchesQuery.isError && state.branchesQuery.isFetching);
  const isUpdatingStatus =
    state.pendingStatusChange !== null &&
    state.togglingEmployeeIds.includes(
      state.pendingStatusChange.employee.employee_id
    );

  return (
    <div className="flex flex-col gap-6">
      {!embedded ? (
        <PageHeading
          eyebrow="Management"
          title="Employees"
          description="Manage employees, home branch assignments, job roles, and account status."
          actions={
            state.canWrite ? (
              <Button
                variant="primary"
                leadingIcon={<Plus className="h-4 w-4" />}
                onClick={() =>
                  state.setFormModalState({ open: true, employee: null })
                }
              >
                Add employee
              </Button>
            ) : undefined
          }
        />
      ) : null}

      {!state.canWrite ? (
        <Alert variant="info" title="Read-only mode">
          Employee changes require the Cloud deployment.
        </Alert>
      ) : null}

      <Card>
        <EmployeesFilterBar
          hasActiveFilters={hasActiveFilters}
          onResetFilters={state.resetFilters}
          searchTerm={state.searchTerm}
          branchId={state.branchFilter}
          statusFilter={state.statusFilter}
          branches={state.branches}
          isBranchesError={state.branchesQuery.isError}
          onSearchChange={state.handleSearchChange}
          onBranchChange={state.handleBranchChange}
          onStatusChange={state.handleStatusChange}
        />

        <EmployeesTable
          employees={state.employees}
          getBranchLabel={state.getBranchLabel}
          getEmployeeProtectionReason={state.getEmployeeProtectionReason}
          isLoading={state.employeesQuery.isPending}
          isUpdating={state.isUpdating}
          isRetrying={state.employeesQuery.isFetching}
          queryError={state.queryError}
          togglingEmployeeIds={state.togglingEmployeeIds}
          hasActiveFilters={hasActiveFilters}
          canWrite={state.canWrite}
          onRetry={() => void state.employeesQuery.refetch()}
          onResetFilters={state.resetFilters}
          onAddEmployee={() =>
            state.setFormModalState({ open: true, employee: null })
          }
          onEdit={(employee) =>
            state.setFormModalState({ open: true, employee })
          }
          linkedEmployeeIds={linkedEmployeeIds}
          onCreateLogin={onCreateLogin}
          onToggleActive={state.requestStatusChange}
        />

        {showPagination ? (
          <Pagination
            className="border-border border-t px-4 py-3"
            page={state.page}
            pageSize={state.pageSize}
            itemCount={state.totalCount}
            hasNextPage={state.hasNextPage}
            isDisabled={state.employeesQuery.isPlaceholderData}
            onPageChange={state.handlePageChange}
          />
        ) : null}
      </Card>

      <EmployeeFormModal
        open={state.canWrite && state.formModalState.open}
        employee={state.formModalState.employee}
        branches={state.branches}
        isBranchesLoading={isBranchesLoading}
        isBranchesError={state.branchesQuery.isError}
        branchesError={state.branchesError}
        isRetryingBranches={state.branchesQuery.isFetching}
        onRetryBranches={() => void state.branchesQuery.refetch()}
        onClose={() => state.setFormModalState({ open: false, employee: null })}
      />

      <StatusConfirmModal
        open={state.canWrite && state.pendingStatusChange !== null}
        mode={state.pendingStatusChange?.nextActive ? 'restore' : 'deactivate'}
        entityType="employee"
        entityName={state.pendingStatusChange?.employee.full_name ?? ''}
        description={
          state.pendingStatusChange?.nextActive
            ? `Restore "${state.pendingStatusChange.employee.full_name}" to active employee status?`
            : `Deactivate "${state.pendingStatusChange?.employee.full_name ?? ''}"?`
        }
        warningTitle={
          state.pendingStatusChange?.nextActive
            ? undefined
            : 'Linked user account impact'
        }
        warningMessage={
          state.pendingStatusChange?.nextActive
            ? undefined
            : 'Deactivating this employee will immediately disable their linked login account and revoke active sessions. Re-activating the employee later will not automatically re-enable login.'
        }
        isPending={isUpdatingStatus}
        error={state.statusChangeError}
        onCancel={state.cancelStatusChange}
        onConfirm={() => void state.confirmStatusChange()}
      />
    </div>
  );
}
