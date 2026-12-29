import {
  queryErrorFeedback,
  type ErrorFeedback,
} from '../../../lib/api/errorFormatting';
import { useEffect, useMemo, useState } from 'react';
import { toast } from '../../../lib/toast';
import type { EntityStatusFilter } from '../../../components/ui/StatusFilterControl';
import { useAllBranchesQuery, type Branch } from '../../../features/branches';
import {
  useAllEmployeesQuery,
  useEmployeesByIdsQuery,
  useEmployeesQuery,
  type Employee,
} from '../../../features/employees';
import { useAuth } from '../../../hooks/useAuth';
import {
  DEFAULT_DEBOUNCE_DELAY_MS,
  useDebouncedValue,
} from '../../../hooks/useDebouncedValue';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import {
  hasNextNumberedPage,
  DEFAULT_PAGE,
  DEFAULT_PAGE_SIZE,
  MAX_PAGE_SIZE,
} from '../../../lib/api/pagination';
import { isUserRole } from '../../../lib/api/normalizers';
import type { User, UserRole } from '../../../types/api';
import { formatUserActionError } from '../schemas/userErrorMapper';
import { isProtectedOrgAdminAccount } from './userEditHelpers';
import {
  useScopedUsersDirectory,
  usePatchUserMutation,
  useUsersQuery,
} from './useUsers';

export type UserRoleFilter = 'all' | UserRole;
export type UserStatusFilter = EntityStatusFilter;

export interface EmployeeDisplay {
  homeBranchId?: string;
  primary: string;
  secondary?: string;
  isUnavailable: boolean;
  isInactive?: boolean;
}

export interface BranchAccessDisplay {
  label: string;
  isMuted: boolean;
}

export interface DirectoryQueryStatus {
  isLoading: boolean;
  isError: boolean;
  isRetrying: boolean;
  errorFeedback?: ErrorFeedback | null;
  onRetry: () => void;
}

export function useUsersPageState() {
  const { currentUser, runtime, branchScope, branchIds, activeBranchId } =
    useAuth();
  const currentUserId = currentUser?.user_id ?? null;
  const canWrite = runtime === 'Cloud';
  const isOrgAdmin = branchScope === 'ALL';

  const defaultAssignedBranchId = useMemo(() => {
    if (isOrgAdmin) return '';
    if (activeBranchId && branchIds.includes(activeBranchId)) {
      return activeBranchId;
    }
    return branchIds[0] ?? '';
  }, [activeBranchId, branchIds, isOrgAdmin]);

  const [searchTerm, setSearchTerm] = useState('');
  const [branchFilter, setBranchFilter] = useState(
    () => defaultAssignedBranchId
  );
  const [roleFilter, setRoleFilter] = useState<UserRoleFilter>('all');
  const [statusFilter, setStatusFilter] = useState<UserStatusFilter>('active');
  const [page, setPage] = useState(DEFAULT_PAGE);
  const [formModalState, setFormModalState] = useState<{
    open: boolean;
    user: User | null;
  }>({ open: false, user: null });
  const [resetPasswordUser, setResetPasswordUser] = useState<User | null>(null);
  const [revokeSessionsUser, setRevokeSessionsUser] = useState<User | null>(
    null
  );
  const [togglingUserIds, setTogglingUserIds] = useState<string[]>([]);
  const [pendingStatusChange, setPendingStatusChange] = useState<{
    user: User;
    nextActive: boolean;
  } | null>(null);
  const [statusChangeError, setStatusChangeError] =
    useState<ErrorFeedback | null>(null);
  const [nowMs, setNowMs] = useState(() => Date.now());

  const effectiveBranchFilter = isOrgAdmin
    ? branchFilter
    : branchIds.includes(branchFilter)
      ? branchFilter
      : defaultAssignedBranchId;

  const canQueryUsers = isOrgAdmin || effectiveBranchFilter.length > 0;
  const debouncedSearch = useDebouncedValue(
    searchTerm.trim(),
    DEFAULT_DEBOUNCE_DELAY_MS
  );
  const hasClientSearch = debouncedSearch.length > 0;
  const isInactiveOnly = statusFilter === 'inactive';
  const usesClientWindow = hasClientSearch || isInactiveOnly;
  const requestedPage = usesClientWindow ? DEFAULT_PAGE : page;
  const requestedPageSize = usesClientWindow
    ? MAX_PAGE_SIZE
    : DEFAULT_PAGE_SIZE;

  const usersQuery = useUsersQuery(
    {
      page: hasClientSearch ? DEFAULT_PAGE : page,
      page_size: requestedPageSize,
      branch_id: effectiveBranchFilter || undefined,
      role: roleFilter === 'all' ? undefined : roleFilter,
      include_inactive: statusFilter !== 'active',
    },
    { enabled: canQueryUsers }
  );
  const isUpdating = useDelayedLoading(usersQuery.isPlaceholderData);

  const users = useMemo(
    () => usersQuery.data?.items ?? [],
    [usersQuery.data?.items]
  );

  // Schedule a single timeout for the earliest upcoming lockout expiry (+1s).
  useEffect(() => {
    let earliestExpiryMs = Number.POSITIVE_INFINITY;
    const currentMs = Date.now();
    for (const user of users) {
      if (!user.lockout_end) continue;
      const parsed = Date.parse(user.lockout_end);
      if (
        Number.isFinite(parsed) &&
        parsed > currentMs &&
        parsed < earliestExpiryMs
      ) {
        earliestExpiryMs = parsed;
      }
    }
    if (!Number.isFinite(earliestExpiryMs)) return;
    // Clamp to the 32-bit signed int limit (~24.8 days) so far-future lockouts
    // never overflow setTimeout to 1ms and spin.
    const MAX_TIMEOUT_MS = 2_147_483_647;
    const delayMs = Math.min(
      MAX_TIMEOUT_MS,
      Math.max(0, earliestExpiryMs - currentMs + 1000)
    );
    const timer = window.setTimeout(() => {
      setNowMs(Date.now());
    }, delayMs);
    return () => window.clearTimeout(timer);
  }, [users, nowMs]);

  const rawTotalCount = usersQuery.data?.total_count ?? 0;
  const rawPageSize = usersQuery.data?.page_size ?? requestedPageSize;

  useEffect(() => {
    if (
      !usesClientWindow &&
      usersQuery.isSuccess &&
      !usersQuery.isPlaceholderData &&
      page > DEFAULT_PAGE &&
      users.length === 0 &&
      rawTotalCount > 0
    ) {
      const clampedPage = Math.max(
        DEFAULT_PAGE,
        Math.ceil(rawTotalCount / Math.max(1, rawPageSize))
      );
      if (clampedPage < page) {
        const timer = window.setTimeout(() => setPage(clampedPage), 0);
        return () => window.clearTimeout(timer);
      }
    }
  }, [
    page,
    rawPageSize,
    rawTotalCount,
    users.length,
    usersQuery.isPlaceholderData,
    usersQuery.isSuccess,
    usesClientWindow,
  ]);

  const isCreatingUser =
    canWrite && formModalState.open && formModalState.user === null;
  const hasCompleteUnfilteredUsers =
    requestedPage === DEFAULT_PAGE &&
    statusFilter === 'all' &&
    roleFilter === 'all' &&
    (isOrgAdmin ? effectiveBranchFilter === '' : branchIds.length === 1) &&
    usersQuery.isSuccess &&
    !usersQuery.isPlaceholderData &&
    usersQuery.data.items.length >= usersQuery.data.total_count;
  const needsFullUsersDirectory =
    isCreatingUser && !hasCompleteUnfilteredUsers && canQueryUsers;

  const allUsersQuery = useScopedUsersDirectory(
    isOrgAdmin ? null : branchIds,
    needsFullUsersDirectory
  );

  // Load only a single bounded employee page on cold mount (`PERF-005`),
  // upgrading to full-directory drain only when Create User or client search opens.
  const needsFullEmployeesDirectory =
    canQueryUsers && (isCreatingUser || hasClientSearch);
  const needsEmployeesPage =
    canQueryUsers &&
    !needsFullEmployeesDirectory &&
    (users.length > 0 || formModalState.open);
  const employeesPageQuery = useEmployeesQuery(
    {
      page: DEFAULT_PAGE,
      page_size: MAX_PAGE_SIZE,
      include_inactive: true,
    },
    { enabled: needsEmployeesPage }
  );
  const allEmployeesQuery = useAllEmployeesQuery(
    { include_inactive: true },
    { enabled: needsFullEmployeesDirectory }
  );

  const page1Employees = useMemo(
    () => employeesPageQuery.data?.items ?? [],
    [employeesPageQuery.data?.items]
  );
  const hasMoreEmployeesThanPage1 =
    needsEmployeesPage &&
    employeesPageQuery.isSuccess &&
    employeesPageQuery.data.total_count > employeesPageQuery.data.items.length;
  const missingEmployeeIds = useMemo(() => {
    if (!hasMoreEmployeesThanPage1) return [];
    const presentIds = new Set(
      page1Employees.map((emp) => emp.employee_id.toLowerCase())
    );
    const missing = new Set<string>();
    for (const user of users) {
      if (!presentIds.has(user.employee_id.toLowerCase())) {
        missing.add(user.employee_id);
      }
    }
    if (
      formModalState.user &&
      !presentIds.has(formModalState.user.employee_id.toLowerCase())
    ) {
      missing.add(formModalState.user.employee_id);
    }
    return Array.from(missing);
  }, [formModalState.user, hasMoreEmployeesThanPage1, page1Employees, users]);
  const missingEmployeesQuery = useEmployeesByIdsQuery(
    missingEmployeeIds,
    missingEmployeeIds.length > 0
  );

  const needsEmployeesDirectory =
    needsFullEmployeesDirectory || needsEmployeesPage;
  const employeesQuery = needsFullEmployeesDirectory
    ? allEmployeesQuery
    : employeesPageQuery;
  const branchesQuery = useAllBranchesQuery({ include_inactive: true });
  const patchUserMutation = usePatchUserMutation();

  const employees: readonly Employee[] = useMemo(
    () => allEmployeesQuery.data ?? page1Employees,
    [allEmployeesQuery.data, page1Employees]
  );

  const employeesById = useMemo(() => {
    const map = new Map<string, Employee>();
    for (const employee of allEmployeesQuery.data ?? page1Employees) {
      map.set(employee.employee_id.toLowerCase(), employee);
    }
    if (!needsFullEmployeesDirectory) {
      for (const employee of missingEmployeesQuery.data) {
        map.set(employee.employee_id.toLowerCase(), employee);
      }
    }
    return map;
  }, [
    allEmployeesQuery.data,
    missingEmployeesQuery.data,
    needsFullEmployeesDirectory,
    page1Employees,
  ]);

  const branches: readonly Branch[] = useMemo(
    () => branchesQuery.data ?? [],
    [branchesQuery.data]
  );

  const branchesById = useMemo(() => {
    const map = new Map<string, Branch>();
    for (const branch of branches) {
      map.set(branch.branch_id.toLowerCase(), branch);
    }
    return map;
  }, [branches]);

  const eligibleEmployees = useMemo(() => {
    if (employeesQuery.isError) return [];
    const completeUsers = hasCompleteUnfilteredUsers
      ? usersQuery.data.items
      : allUsersQuery.isError
        ? null
        : (allUsersQuery.data ?? null);
    if (!completeUsers) return [];
    const assignedIds = new Set(
      completeUsers.map((user) => user.employee_id.toLowerCase())
    );
    return employees.filter(
      (employee) =>
        employee.is_active &&
        (isOrgAdmin || branchIds.includes(employee.branch_id)) &&
        !assignedIds.has(employee.employee_id.toLowerCase())
    );
  }, [
    allUsersQuery.data,
    allUsersQuery.isError,
    branchIds,
    employees,
    employeesQuery.isError,
    hasCompleteUnfilteredUsers,
    isOrgAdmin,
    usersQuery.data,
  ]);

  const getEmployeeDisplay = (employeeId: string): EmployeeDisplay => {
    if (employeesQuery.isError) {
      return { primary: 'Employee unavailable', isUnavailable: true };
    }
    if (!needsEmployeesDirectory || employeesQuery.isPending) {
      return { primary: 'Loading employee...', isUnavailable: false };
    }
    const employee = employeesById.get(employeeId.toLowerCase());
    if (!employee) {
      if (
        !needsFullEmployeesDirectory &&
        missingEmployeeIds.some(
          (id) => id.toLowerCase() === employeeId.toLowerCase()
        ) &&
        missingEmployeesQuery.isPending
      ) {
        return { primary: 'Loading employee...', isUnavailable: false };
      }
      return { primary: 'Employee unavailable', isUnavailable: true };
    }
    return {
      primary: employee.full_name,
      homeBranchId: employee.branch_id,
      secondary: employee.employee_no,
      isUnavailable: false,
      isInactive: !employee.is_active,
    };
  };

  const getBranchAccessDisplay = (user: User): BranchAccessDisplay => {
    if (user.branch_scope === 'ALL') {
      return { label: 'All branches', isMuted: false };
    }
    if (user.branch_ids.length === 0) {
      return { label: 'No branches assigned', isMuted: true };
    }
    if (branchesQuery.isPending) {
      return { label: 'Loading branches...', isMuted: true };
    }
    const resolvedCodes: string[] = [];
    for (const branchId of user.branch_ids) {
      const branch = branchesById.get(branchId.toLowerCase());
      if (branch) {
        resolvedCodes.push(branch.branch_code);
      }
    }
    if (resolvedCodes.length === user.branch_ids.length) {
      return { label: resolvedCodes.join(', '), isMuted: false };
    }
    const count = user.branch_ids.length;
    const countLabel = `${count} ${count === 1 ? 'branch' : 'branches'}`;
    if (resolvedCodes.length > 0) {
      return {
        label: `${resolvedCodes.join(', ')} (${countLabel})`,
        isMuted: false,
      };
    }
    return { label: countLabel, isMuted: true };
  };

  const hasInactiveAssignedBranch = (user: User): boolean => {
    if (user.branch_scope !== 'ASSIGNED' || branchesQuery.isPending) {
      return false;
    }
    return user.branch_ids.some((id) => {
      const branch = branchesById.get(id.toLowerCase());
      return branch !== undefined && !branch.is_active;
    });
  };

  const allFilteredUsers = useMemo(() => {
    const statusScoped = isInactiveOnly
      ? users.filter((user) => !user.is_active)
      : users;
    const normalizedSearch = debouncedSearch.toLowerCase();
    if (!normalizedSearch) return statusScoped;
    return statusScoped.filter((user) => {
      const employee = employeesById.get(user.employee_id.toLowerCase());
      return (
        user.username.toLowerCase().includes(normalizedSearch) ||
        (employee?.full_name.toLowerCase().includes(normalizedSearch) ??
          false) ||
        (employee?.employee_no.toLowerCase().includes(normalizedSearch) ??
          false)
      );
    });
  }, [debouncedSearch, employeesById, isInactiveOnly, users]);

  const isClientPaginatedInactive = isInactiveOnly && !hasClientSearch;
  const filteredUsers = useMemo(() => {
    if (!isClientPaginatedInactive) return allFilteredUsers;
    const start = (page - 1) * DEFAULT_PAGE_SIZE;
    return allFilteredUsers.slice(start, start + DEFAULT_PAGE_SIZE);
  }, [allFilteredUsers, isClientPaginatedInactive, page]);

  const pageSize = isClientPaginatedInactive
    ? DEFAULT_PAGE_SIZE
    : (usersQuery.data?.page_size ?? requestedPageSize);
  const hasNextPage = hasClientSearch
    ? false
    : isClientPaginatedInactive
      ? page * DEFAULT_PAGE_SIZE < allFilteredUsers.length
      : hasNextNumberedPage(usersQuery.data);
  const totalCount = hasClientSearch
    ? allFilteredUsers.length
    : isClientPaginatedInactive
      ? usersQuery.data
        ? allFilteredUsers.length
        : null
      : (usersQuery.data?.total_count ?? null);

  useEffect(() => {
    if (
      isClientPaginatedInactive &&
      usersQuery.isSuccess &&
      !usersQuery.isPlaceholderData &&
      page > DEFAULT_PAGE &&
      filteredUsers.length === 0 &&
      allFilteredUsers.length > 0
    ) {
      const clampedPage = Math.max(
        DEFAULT_PAGE,
        Math.ceil(allFilteredUsers.length / DEFAULT_PAGE_SIZE)
      );
      if (clampedPage < page) {
        const timer = window.setTimeout(() => setPage(clampedPage), 0);
        return () => window.clearTimeout(timer);
      }
    }
  }, [
    allFilteredUsers.length,
    filteredUsers.length,
    isClientPaginatedInactive,
    page,
    usersQuery.isPlaceholderData,
    usersQuery.isSuccess,
  ]);

  const canManageUser = (target: User): boolean => {
    if (!canWrite) return false;
    if (isOrgAdmin) return true;
    if (target.role === 'Admin' || target.branch_scope === 'ALL') return false;
    if (branchIds.length === 0) return false;
    if (target.branch_ids.length > 0) {
      return target.branch_ids.every((id) => branchIds.includes(id));
    }
    const employee = employeesById.get(target.employee_id.toLowerCase());
    return employee !== undefined && branchIds.includes(employee.branch_id);
  };

  const handleSearchChange = (nextSearch: string) => {
    setSearchTerm(nextSearch);
    setPage(DEFAULT_PAGE);
  };

  const handleBranchChange = (nextBranchId: string) => {
    if (!isOrgAdmin && !branchIds.includes(nextBranchId)) return;
    setBranchFilter(nextBranchId);
    setPage(DEFAULT_PAGE);
  };

  const handleRoleChange = (nextValue: string) => {
    const nextRole: UserRoleFilter = isUserRole(nextValue) ? nextValue : 'all';
    setRoleFilter(nextRole);
    setPage(DEFAULT_PAGE);
  };

  const handleStatusChange = (nextStatus: UserStatusFilter) => {
    setStatusFilter(nextStatus);
    setPage(DEFAULT_PAGE);
  };

  const resetFilters = () => {
    setSearchTerm('');
    setBranchFilter(isOrgAdmin ? '' : defaultAssignedBranchId);
    setRoleFilter('all');
    setStatusFilter('active');
    setPage(DEFAULT_PAGE);
  };

  const handlePageChange = (nextPage: number) => {
    if (nextPage < DEFAULT_PAGE) return;
    if (nextPage > page && !hasNextPage) return;
    setPage(nextPage);
  };

  const requestStatusChange = (user: User, nextActive: boolean) => {
    const isProtectedOrgAdmin =
      isProtectedOrgAdminAccount(user) && user.is_active && !nextActive;
    if (
      !canWrite ||
      !canManageUser(user) ||
      currentUserId === user.user_id ||
      isProtectedOrgAdmin ||
      hasInactiveAssignedBranch(user) ||
      togglingUserIds.includes(user.user_id)
    ) {
      return;
    }
    setStatusChangeError(null);
    setPendingStatusChange({ user, nextActive });
  };

  const cancelStatusChange = () => {
    if (
      pendingStatusChange &&
      togglingUserIds.includes(pendingStatusChange.user.user_id)
    ) {
      return;
    }
    setPendingStatusChange(null);
    setStatusChangeError(null);
  };

  const confirmStatusChange = async () => {
    if (!pendingStatusChange) return;
    const { user, nextActive } = pendingStatusChange;
    const isProtectedOrgAdmin =
      isProtectedOrgAdminAccount(user) && user.is_active && !nextActive;
    if (
      !canWrite ||
      !canManageUser(user) ||
      currentUserId === user.user_id ||
      isProtectedOrgAdmin ||
      hasInactiveAssignedBranch(user) ||
      togglingUserIds.includes(user.user_id)
    ) {
      return;
    }
    setStatusChangeError(null);
    setTogglingUserIds((prev) => [...prev, user.user_id]);
    try {
      await patchUserMutation.mutateAsync({
        userId: user.user_id,
        payload: { is_active: nextActive },
      });
      toast.success(
        `${user.username} marked ${nextActive ? 'active' : 'inactive'}`
      );
      setPendingStatusChange(null);
    } catch (error) {
      const feedback = formatUserActionError(
        error,
        'Unable to update user status.',
        nextActive
          ? 'Could not restore user account'
          : 'Could not deactivate user account'
      );
      setStatusChangeError(feedback);
    } finally {
      setTogglingUserIds((prev) => prev.filter((id) => id !== user.user_id));
    }
  };

  const referenceNowMs = Math.max(nowMs, usersQuery.dataUpdatedAt);

  const isEmployeesLoading =
    needsEmployeesDirectory &&
    (employeesQuery.isPending ||
      (employeesQuery.isError && employeesQuery.isFetching));
  const isAllUsersLoading =
    needsFullUsersDirectory &&
    (allUsersQuery.isPending ||
      (allUsersQuery.isError && allUsersQuery.isFetching));
  const isAllUsersError = needsFullUsersDirectory && allUsersQuery.isError;

  const employeesDirectoryError = employeesQuery.isError
    ? employeesQuery.error
    : isAllUsersError
      ? allUsersQuery.error
      : null;

  const employeesDirectory: DirectoryQueryStatus = {
    isLoading: isEmployeesLoading || isAllUsersLoading,
    isError: employeesQuery.isError || isAllUsersError,
    isRetrying:
      employeesQuery.isFetching ||
      (needsFullUsersDirectory && allUsersQuery.isFetching),
    errorFeedback:
      employeesQuery.isError || isAllUsersError
        ? queryErrorFeedback(employeesDirectoryError, {
            fallbackTitle: 'Employees unavailable',
            fallbackMessage: 'Eligible employee options could not be loaded.',
          })
        : null,
    onRetry: () => {
      if (employeesQuery.isError) void employeesQuery.refetch();
      if (isAllUsersError) void allUsersQuery.refetch();
    },
  };

  const branchesDirectory: DirectoryQueryStatus = {
    isLoading:
      branchesQuery.isPending ||
      (branchesQuery.isError && branchesQuery.isFetching),
    isError: branchesQuery.isError,
    isRetrying: branchesQuery.isFetching,
    errorFeedback: branchesQuery.isError
      ? queryErrorFeedback(branchesQuery.error, {
          fallbackTitle: 'Branches unavailable',
          fallbackMessage: 'Branch access options could not be loaded.',
        })
      : null,
    onRetry: () => {
      void branchesQuery.refetch();
    },
  };

  const queryError = usersQuery.isError
    ? queryErrorFeedback(usersQuery.error, {
        fallbackTitle: 'Could not load user accounts',
        fallbackMessage: 'Unable to load user accounts.',
      })
    : null;
  const missingEmployeesError =
    !needsFullEmployeesDirectory && missingEmployeesQuery.isError
      ? queryErrorFeedback(missingEmployeesQuery.error, {
          fallbackTitle: 'Some employee details could not be loaded',
          fallbackMessage: 'Unable to load linked employee names for all rows.',
        })
      : null;
  const hasActiveFilters =
    searchTerm.trim().length > 0 ||
    (isOrgAdmin
      ? effectiveBranchFilter !== ''
      : effectiveBranchFilter !== defaultAssignedBranchId) ||
    roleFilter !== 'all' ||
    statusFilter !== 'active';

  const handleOpenEdit = (user: User) => {
    const isSelf = currentUserId === user.user_id;
    if (canManageUser(user) && !(isSelf && user.branch_scope === 'ALL')) {
      setFormModalState({ open: true, user });
    }
  };
  const handleOpenResetPassword = (user: User) => {
    if (canManageUser(user) && currentUserId !== user.user_id) {
      setResetPasswordUser(user);
    }
  };
  const handleOpenRevokeSessions = (user: User) => {
    if (canManageUser(user) && currentUserId !== user.user_id) {
      setRevokeSessionsUser(user);
    }
  };

  return {
    currentUserId,
    canWrite,
    isOrgAdmin,
    canQueryUsers,
    allowedBranchIds: branchIds,
    defaultAssignedBranchId,
    canManageUser,
    hasInactiveAssignedBranch,
    handleOpenEdit,
    handleOpenResetPassword,
    handleOpenRevokeSessions,
    searchTerm,
    handleSearchChange,
    branchFilter: effectiveBranchFilter,
    roleFilter,
    statusFilter,
    hasActiveFilters,
    hasClientSearch,
    usesClientWindow,
    queryError,
    missingEmployeesError,
    isRetryingMissingEmployees: missingEmployeesQuery.isFetching,
    onRetryMissingEmployees: () => {
      void missingEmployeesQuery.refetch();
    },
    page: hasClientSearch ? DEFAULT_PAGE : page,
    pageSize,
    totalCount,
    hasNextPage,
    branches,
    eligibleEmployees,
    getEmployeeDisplay,
    getBranchAccessDisplay,
    usersQuery,
    isUpdating,
    employeesDirectory,
    branchesDirectory,
    filteredUsers,
    referenceNowMs,
    formModalState,
    setFormModalState,
    resetPasswordUser,
    setResetPasswordUser,
    revokeSessionsUser,
    setRevokeSessionsUser,
    togglingUserIds,
    pendingStatusChange,
    statusChangeError,
    handleBranchChange,
    handleRoleChange,
    handleStatusChange,
    resetFilters,
    handlePageChange,
    requestStatusChange,
    confirmStatusChange,
    cancelStatusChange,
  };
}
