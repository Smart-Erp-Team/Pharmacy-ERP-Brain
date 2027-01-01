import {
  queryErrorFeedback,
  type ErrorFeedback,
} from '../../../lib/api/errorFormatting';
import { useQueryClient } from '@tanstack/react-query';
import { useEffect, useMemo, useState } from 'react';
import { toast } from '../../../lib/toast';
import { useAllBranchesQuery, type Branch } from '../../../features/branches';
import { useAuth } from '../../../hooks/useAuth';
import {
  DEFAULT_DEBOUNCE_DELAY_MS,
  useDebouncedValue,
} from '../../../hooks/useDebouncedValue';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import { formatBranchLabel } from '../../../lib/formatCurrencyAmount';
import {
  hasNextNumberedPage,
  DEFAULT_PAGE,
  DEFAULT_PAGE_SIZE,
  MAX_PAGE_SIZE,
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
  const debouncedSearch = useDebouncedValue(
    searchTerm.trim(),
    DEFAULT_DEBOUNCE_DELAY_MS
  );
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
  const [pendingStatusChange, setPendingStatusChange] = useState<{
    employee: Employee;
    nextActive: boolean;
  } | null>(null);
  const [statusChangeError, setStatusChangeError] =
    useState<ErrorFeedback | null>(null);

  const branchesQuery = useAllBranchesQuery({
    include_inactive: true,
  });

  const isInactiveOnly = statusFilter === 'inactive';
  const employeesQuery = useEmployeesQuery({
    page: isInactiveOnly ? DEFAULT_PAGE : effectivePage,
    page_size: isInactiveOnly ? MAX_PAGE_SIZE : DEFAULT_PAGE_SIZE,
    branch_id: branchFilter || undefined,
    include_inactive: statusFilter !== 'active',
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

  const rawEmployees = useMemo(
    () => employeesQuery.data?.items ?? [],
    [employeesQuery.data?.items]
  );
  const inactiveEmployees = useMemo(
    () => (isInactiveOnly ? rawEmployees.filter((e) => !e.is_active) : []),
    [isInactiveOnly, rawEmployees]
  );
  const employees = useMemo(() => {
    if (!isInactiveOnly) return rawEmployees;
    const start = (effectivePage - 1) * DEFAULT_PAGE_SIZE;
    return inactiveEmployees.slice(start, start + DEFAULT_PAGE_SIZE);
  }, [effectivePage, inactiveEmployees, isInactiveOnly, rawEmployees]);
  const totalCount = isInactiveOnly
    ? employeesQuery.data
      ? inactiveEmployees.length
      : null
    : (employeesQuery.data?.total_count ?? null);
  const pageSize = isInactiveOnly
    ? DEFAULT_PAGE_SIZE
    : (employeesQuery.data?.page_size ?? DEFAULT_PAGE_SIZE);
  const hasNextPage = isInactiveOnly
    ? effectivePage * DEFAULT_PAGE_SIZE < inactiveEmployees.length
    : hasNextNumberedPage(employeesQuery.data);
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

  const handleStatusChange = (nextValue: EmployeeStatusFilter) => {
    setStatusFilter(nextValue);
    setPaging({
      scope: `${debouncedSearch}|${branchFilter}|${nextValue}`,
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

  const requestStatusChange = (employee: Employee, nextActive: boolean) => {
    if (!canWrite || togglingEmployeeIds.includes(employee.employee_id)) {
      return;
    }
    if (employee.is_active && !nextActive) {
      if (getEmployeeProtectionReason(employee)) {
        return;
      }
    }
    setStatusChangeError(null);
    setPendingStatusChange({ employee, nextActive });
  };

  const confirmStatusChange = async () => {
    if (!canWrite || !pendingStatusChange) {
      return;
    }
    const { employee: target, nextActive } = pendingStatusChange;
    if (!nextActive && getEmployeeProtectionReason(target) !== null) {
      return;
    }
    if (togglingEmployeeIds.includes(target.employee_id)) {
      return;
    }
    setStatusChangeError(null);
    setTogglingEmployeeIds((prev) => [...prev, target.employee_id]);
    try {
      await updateEmployeeMutation.mutateAsync({
        employeeId: target.employee_id,
        payload: { is_active: nextActive },
      });
      if (!target.is_active && nextActive) {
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
        toast.success(`${target.full_name} marked inactive`);
      }
      setPendingStatusChange(null);
    } catch (error) {
      setStatusChangeError(
        formatEmployeeActionError(error, 'Unable to update employee status.', {
          isDeactivating: !nextActive,
          defaultTitle: nextActive
            ? 'Could not restore employee'
            : 'Could not deactivate employee',
        })
      );
    } finally {
      setTogglingEmployeeIds((prev) =>
        prev.filter((id) => id !== target.employee_id)
      );
    }
  };

  const cancelStatusChange = () => {
    if (
      pendingStatusChange &&
      togglingEmployeeIds.includes(pendingStatusChange.employee.employee_id)
    ) {
      return;
    }
    setPendingStatusChange(null);
    setStatusChangeError(null);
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
    pendingStatusChange,
    statusChangeError,
    handleSearchChange,
    handleBranchChange,
    handleStatusChange,
    resetFilters,
    handlePageChange,
    requestStatusChange,
    confirmStatusChange,
    cancelStatusChange,
  };
}
