import {
  formatApiErrorMessage,
  getServerSupportTraceId,
  errorFeedback,
  type ErrorFeedback,
} from '../../../lib/api/errorFormatting';
import { useEffect, useMemo, useState } from 'react';
import { toast } from '../../../lib/toast';
import { useAllBranchesQuery, type Branch } from '../../../features/branches';
import { useAuth } from '../../../hooks/useAuth';
import { useDebouncedValue } from '../../../hooks/useDebouncedValue';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import {
  hasNextNumberedPage,
  DEFAULT_PAGE,
  DEFAULT_PAGE_SIZE,
} from '../../../lib/api/pagination';
import type { Employee } from '../../../types/api';
import type { EmployeeStatusFilter } from '../components/EmployeesFilterBar';
import { useEmployeesQuery, useUpdateEmployeeMutation } from './useEmployees';

export function useEmployeesPageState() {
  const { runtime } = useAuth();
  const canWrite = runtime === 'Cloud';

  const [searchTerm, setSearchTerm] = useState('');
  const [branchFilter, setBranchFilter] = useState('');
  const [statusFilter, setStatusFilter] =
    useState<EmployeeStatusFilter>('active');
  const debouncedSearch = useDebouncedValue(searchTerm.trim());
  const scopeKey = `${debouncedSearch}|${branchFilter}|${statusFilter}`;
  const [paging, setPaging] = useState<{ scope: string; page: number }>({
    scope: scopeKey,
    page: DEFAULT_PAGE,
  });
  const effectivePage = paging.scope === scopeKey ? paging.page : DEFAULT_PAGE;

  // Reset stored page whenever the filter scope changes so clearing back to a
  // prior filter never restores a stale page > 1 (without render-phase setState).
  useEffect(() => {
    return () => {
      setPaging((current) =>
        current.page === DEFAULT_PAGE
          ? current
          : { scope: '', page: DEFAULT_PAGE }
      );
    };
  }, [scopeKey]);
  const [formModalState, setFormModalState] = useState<{
    open: boolean;
    employee: Employee | null;
  }>({ open: false, employee: null });
  const [togglingEmployeeId, setTogglingEmployeeId] = useState<string | null>(
    null
  );
  const [pendingDeactivateEmployee, setPendingDeactivateEmployee] =
    useState<Employee | null>(null);
  const [deactivateError, setDeactivateError] = useState<ErrorFeedback | null>(
    null
  );

  const branchesQuery = useAllBranchesQuery({
    include_inactive: true,
  });

  const employeesQuery = useEmployeesQuery({
    page: effectivePage,
    page_size: DEFAULT_PAGE_SIZE,
    branch_id: branchFilter || undefined,
    include_inactive: statusFilter === 'all',
    search: debouncedSearch || undefined,
  });
  const isUpdating = useDelayedLoading(employeesQuery.isPlaceholderData);

  const updateEmployeeMutation = useUpdateEmployeeMutation();

  const branches: readonly Branch[] = useMemo(
    () => branchesQuery.data ?? [],
    [branchesQuery.data]
  );

  const branchLabels = useMemo(() => {
    const map = new Map<string, string>();
    for (const branch of branches) {
      map.set(branch.branch_id, `${branch.branch_code} — ${branch.name}`);
    }
    return map;
  }, [branches]);

  const getBranchLabel = (branchId: string): string => {
    if (branchesQuery.isError) {
      return 'Branch unavailable';
    }
    if (branchesQuery.isPending) {
      return 'Loading branch...';
    }
    return branchLabels.get(branchId) ?? 'Branch unavailable';
  };

  const employees = employeesQuery.data?.items ?? [];
  const totalCount = employeesQuery.data?.total_count ?? null;
  const pageSize = employeesQuery.data?.page_size ?? DEFAULT_PAGE_SIZE;
  const hasNextPage = hasNextNumberedPage(employeesQuery.data);

  const handleSearchChange = (nextSearch: string) => {
    setSearchTerm(nextSearch);
  };

  const handleBranchChange = (nextBranchId: string) => {
    setBranchFilter(nextBranchId);
    setPaging({
      scope: `${debouncedSearch}|${nextBranchId}|${statusFilter}`,
      page: DEFAULT_PAGE,
    });
  };

  const handleStatusChange = (nextValue: string) => {
    const nextFilter: EmployeeStatusFilter =
      nextValue === 'all' ? 'all' : 'active';
    setStatusFilter(nextFilter);
    setPaging({
      scope: `${debouncedSearch}|${branchFilter}|${nextFilter}`,
      page: DEFAULT_PAGE,
    });
  };

  const resetFilters = () => {
    setSearchTerm('');
    setBranchFilter('');
    setStatusFilter('active');
    setPaging({
      scope: '||active',
      page: DEFAULT_PAGE,
    });
  };

  const handlePageChange = (nextPage: number) => {
    if (nextPage < DEFAULT_PAGE) {
      return;
    }
    if (nextPage > effectivePage && !hasNextPage) {
      return;
    }
    setPaging({ scope: scopeKey, page: nextPage });
  };

  const handleToggleActive = async (
    employee: Employee,
    nextActive: boolean
  ) => {
    if (!canWrite) {
      return;
    }
    if (employee.is_active && !nextActive) {
      setDeactivateError(null);
      setPendingDeactivateEmployee(employee);
      return;
    }

    setTogglingEmployeeId(employee.employee_id);
    try {
      await updateEmployeeMutation.mutateAsync({
        employeeId: employee.employee_id,
        payload: { is_active: nextActive },
      });
      if (!employee.is_active && nextActive) {
        toast.success(
          `${employee.full_name} marked active. Linked login account is not automatically re-enabled — re-enable it on User Accounts.`
        );
      } else {
        toast.success(`${employee.full_name} marked inactive`);
      }
    } catch (error) {
      toast.error(
        formatApiErrorMessage(error, 'Unable to update employee status.'),
        { supportRef: getServerSupportTraceId(error) }
      );
    } finally {
      setTogglingEmployeeId(null);
    }
  };

  const confirmDeactivateEmployee = async () => {
    if (
      !canWrite ||
      !pendingDeactivateEmployee ||
      togglingEmployeeId === pendingDeactivateEmployee.employee_id
    ) {
      return;
    }
    setDeactivateError(null);
    setTogglingEmployeeId(pendingDeactivateEmployee.employee_id);
    try {
      await updateEmployeeMutation.mutateAsync({
        employeeId: pendingDeactivateEmployee.employee_id,
        payload: { is_active: false },
      });
      toast.success(`${pendingDeactivateEmployee.full_name} marked inactive`);
      setPendingDeactivateEmployee(null);
    } catch (error) {
      const message = formatApiErrorMessage(
        error,
        'Unable to update employee status.'
      );
      setDeactivateError(errorFeedback(error, message));
    } finally {
      setTogglingEmployeeId(null);
    }
  };

  const cancelDeactivateEmployee = () => {
    if (
      pendingDeactivateEmployee &&
      togglingEmployeeId === pendingDeactivateEmployee.employee_id
    ) {
      return;
    }
    setPendingDeactivateEmployee(null);
    setDeactivateError(null);
  };

  return {
    canWrite,
    searchTerm,
    branchFilter,
    statusFilter,
    page: effectivePage,
    pageSize,
    totalCount,
    hasNextPage,
    branches,
    getBranchLabel,
    branchesQuery,
    employees,
    employeesQuery,
    isUpdating,
    formModalState,
    setFormModalState,
    togglingEmployeeId,
    pendingDeactivateEmployee,
    deactivateError,
    handleSearchChange,
    handleBranchChange,
    handleStatusChange,
    resetFilters,
    handlePageChange,
    handleToggleActive,
    confirmDeactivateEmployee,
    cancelDeactivateEmployee,
  };
}
