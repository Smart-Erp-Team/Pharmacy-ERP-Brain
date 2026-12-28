import {
  queryErrorFeedback,
  type ErrorFeedback,
} from '../../../lib/api/errorFormatting';
import { useQueryClient } from '@tanstack/react-query';
import { useEffect, useMemo, useState } from 'react';
import { toast } from '../../../lib/toast';
import { useAllBranchesQuery, type Branch } from '../../../features/branches';
import { useAuth } from '../../../hooks/useAuth';
import { useDebouncedValue } from '../../../hooks/useDebouncedValue';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import { formatBranchLabel } from '../../../lib/formatCurrencyAmount';
import {
  hasNextNumberedPage,
  DEFAULT_PAGE,
  DEFAULT_PAGE_SIZE,
} from '../../../lib/api/pagination';
import {
  getProtectedOrgAdminEmployeeIds,
  useProtectedOrgAdminEmployeeIdsQuery,
} from '../../../lib/usersCache';
import type { Employee } from '../../../types/api';
import type { EmployeeStatusFilter } from '../components/EmployeesFilterBar';
import { formatEmployeeActionError } from '../schemas/employeeErrorMapper';
import { useEmployeesQuery, useUpdateEmployeeMutation } from './useEmployees';

export interface UseEmployeesPageStateOptions {
  readonly onGoToLoginAccounts?: () => void;
}

export function useEmployeesPageState(
  options: UseEmployeesPageStateOptions = {}
) {
  const queryClient = useQueryClient();
  const { currentUser, runtime, branchScope, can } = useAuth();
  const canWrite = runtime === 'Cloud';
  const canReadOrgAdmins =
    canWrite && can('user:admin') && branchScope === 'ALL';
  const currentEmployeeId = currentUser?.employee_id?.toLowerCase() ?? null;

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
  const [togglingEmployeeIds, setTogglingEmployeeIds] = useState<string[]>([]);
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
      map.set(branch.branch_id, formatBranchLabel(branch));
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
  const orgAdminsQuery = useProtectedOrgAdminEmployeeIdsQuery({
    enabled: canReadOrgAdmins,
  });
  const cachedProtectedIds = getProtectedOrgAdminEmployeeIds(queryClient);
  const protectedOrgAdminEmployeeIds = useMemo(() => {
    const merged = new Set(cachedProtectedIds);
    if (orgAdminsQuery.data) {
      for (const id of orgAdminsQuery.data) {
        merged.add(id);
      }
    }
    return merged;
  }, [cachedProtectedIds, orgAdminsQuery.data]);

  const getEmployeeProtectionReason = (employee: Employee): string | null => {
    if (!employee.is_active) return null;
    const empId = employee.employee_id.toLowerCase();
    if (currentEmployeeId && empId === currentEmployeeId) {
      return 'You cannot deactivate your own employee record.';
    }
    if (protectedOrgAdminEmployeeIds.has(empId)) {
      return 'Employees linked to active organization-wide Admin accounts cannot be deactivated.';
    }
    return null;
  };

  useEffect(() => {
    if (
      employeesQuery.isSuccess &&
      !employeesQuery.isPlaceholderData &&
      effectivePage > DEFAULT_PAGE &&
      employees.length === 0 &&
      (totalCount ?? 0) > 0
    ) {
      const clampedPage = Math.max(
        DEFAULT_PAGE,
        Math.ceil((totalCount ?? 0) / Math.max(1, pageSize))
      );
      if (clampedPage < effectivePage) {
        const timer = window.setTimeout(
          () => setPaging({ scope: scopeKey, page: clampedPage }),
          0
        );
        return () => window.clearTimeout(timer);
      }
    }
  }, [
    effectivePage,
    employees.length,
    employeesQuery.isPlaceholderData,
    employeesQuery.isSuccess,
    pageSize,
    scopeKey,
    totalCount,
  ]);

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
    if (!canWrite || togglingEmployeeIds.includes(employee.employee_id)) {
      return;
    }
    if (employee.is_active && !nextActive) {
      if (getEmployeeProtectionReason(employee)) {
        return;
      }
      setDeactivateError(null);
      setPendingDeactivateEmployee(employee);
      return;
    }

    setTogglingEmployeeIds((prev) => [...prev, employee.employee_id]);
    try {
      await updateEmployeeMutation.mutateAsync({
        employeeId: employee.employee_id,
        payload: { is_active: nextActive },
      });
      if (!employee.is_active && nextActive) {
        toast.success(
          'Employee reactivated. Re-enable their login in Login Accounts if needed.',
          options.onGoToLoginAccounts
            ? {
                action: {
                  label: 'Login Accounts',
                  onClick: options.onGoToLoginAccounts,
                },
              }
            : undefined
        );
      } else {
        toast.success(`${employee.full_name} marked inactive`);
      }
    } catch (error) {
      const feedback = formatEmployeeActionError(
        error,
        'Unable to update employee status.',
        { isDeactivating: !nextActive }
      );
      toast.error(feedback.message, { supportRef: feedback.supportRef });
    } finally {
      setTogglingEmployeeIds((prev) =>
        prev.filter((id) => id !== employee.employee_id)
      );
    }
  };

  const confirmDeactivateEmployee = async () => {
    if (
      !canWrite ||
      !pendingDeactivateEmployee ||
      getEmployeeProtectionReason(pendingDeactivateEmployee) !== null ||
      togglingEmployeeIds.includes(pendingDeactivateEmployee.employee_id)
    ) {
      return;
    }
    const target = pendingDeactivateEmployee;
    setDeactivateError(null);
    setTogglingEmployeeIds((prev) => [...prev, target.employee_id]);
    try {
      await updateEmployeeMutation.mutateAsync({
        employeeId: target.employee_id,
        payload: { is_active: false },
      });
      toast.success(`${target.full_name} marked inactive`);
      setPendingDeactivateEmployee(null);
    } catch (error) {
      setDeactivateError(
        formatEmployeeActionError(error, 'Unable to update employee status.', {
          isDeactivating: true,
          defaultTitle: 'Could not deactivate employee',
        })
      );
    } finally {
      setTogglingEmployeeIds((prev) =>
        prev.filter((id) => id !== target.employee_id)
      );
    }
  };

  const cancelDeactivateEmployee = () => {
    if (
      pendingDeactivateEmployee &&
      togglingEmployeeIds.includes(pendingDeactivateEmployee.employee_id)
    ) {
      return;
    }
    setPendingDeactivateEmployee(null);
    setDeactivateError(null);
  };

  const queryError = employeesQuery.isError
    ? queryErrorFeedback(employeesQuery.error, {
        fallbackTitle: 'Could not load employees',
        fallbackMessage: 'Unable to load employees.',
      })
    : null;

  const branchesError = branchesQuery.isError
    ? queryErrorFeedback(branchesQuery.error, {
        fallbackTitle: 'Branches unavailable',
        fallbackMessage: 'Home branch options could not be loaded.',
      })
    : null;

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
    getEmployeeProtectionReason,
    branchesQuery,
    branchesError,
    employees,
    employeesQuery,
    queryError,
    isUpdating,
    formModalState,
    setFormModalState,
    togglingEmployeeIds,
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
