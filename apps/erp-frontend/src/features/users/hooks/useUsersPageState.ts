import {
  formatApiErrorMessage,
  getServerSupportTraceId,
} from '../../../lib/api/errorFormatting';
import { useEffect, useMemo, useState } from 'react';
import { toast } from '../../../lib/toast';
import { useAllBranchesQuery, type Branch } from '../../../features/branches';
import {
  useAllEmployeesQuery,
  type Employee,
} from '../../../features/employees';
import { useAuth } from '../../../hooks/useAuth';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import {
  hasNextNumberedPage,
  DEFAULT_PAGE,
  DEFAULT_PAGE_SIZE,
  MAX_PAGE_SIZE,
} from '../../../lib/api/pagination';
import { isUserRole } from '../../../lib/api/normalizers';
import type { User, UserRole } from '../../../types/api';
import { isProtectedOrgAdminAccount } from './userEditHelpers';
import {
  useScopedUsersDirectory,
  usePatchUserMutation,
  useUsersQuery,
} from './useUsers';

export type UserRoleFilter = 'all' | UserRole;
export type UserStatusFilter = 'active' | 'all';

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
  const [nowMs, setNowMs] = useState(() => Date.now());

  const effectiveBranchFilter = isOrgAdmin
    ? branchFilter
    : branchIds.includes(branchFilter)
      ? branchFilter
      : defaultAssignedBranchId;

  const canQueryUsers = isOrgAdmin || effectiveBranchFilter.length > 0;
  const hasClientSearch = searchTerm.trim().length > 0;
  const requestedPage = hasClientSearch ? DEFAULT_PAGE : page;
  const requestedPageSize = hasClientSearch ? MAX_PAGE_SIZE : DEFAULT_PAGE_SIZE;

  const usersQuery = useUsersQuery(
    {
      page: requestedPage,
      page_size: requestedPageSize,
      branch_id: effectiveBranchFilter || undefined,
      role: roleFilter === 'all' ? undefined : roleFilter,
      include_inactive: statusFilter === 'all',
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
      !hasClientSearch &&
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
    hasClientSearch,
    page,
    rawPageSize,
    rawTotalCount,
    users.length,
    usersQuery.isPlaceholderData,
    usersQuery.isSuccess,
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

  // Avoid draining the full employee directory before users load or modal opens.
  const needsEmployeesDirectory =
    canQueryUsers &&
    (isCreatingUser || formModalState.open || users.length > 0);
  const employeesQuery = useAllEmployeesQuery(
    { include_inactive: true },
    { enabled: needsEmployeesDirectory }
  );
  const branchesQuery = useAllBranchesQuery({ include_inactive: true });
  const patchUserMutation = usePatchUserMutation();

  const employees: readonly Employee[] = useMemo(
    () => employeesQuery.data ?? [],
    [employeesQuery.data]
  );

  const branches: readonly Branch[] = useMemo(
    () => branchesQuery.data ?? [],
    [branchesQuery.data]
  );

  const employeesById = useMemo(() => {
    const map = new Map<string, Employee>();
    for (const employee of employees) {
      map.set(employee.employee_id.toLowerCase(), employee);
    }
    return map;
  }, [employees]);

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

  const filteredUsers = useMemo(() => {
    const normalizedSearch = searchTerm.trim().toLowerCase();
    if (!normalizedSearch) return users;
    return users.filter((user) => {
      const employee = employeesById.get(user.employee_id.toLowerCase());
      return (
        user.username.toLowerCase().includes(normalizedSearch) ||
        (employee?.full_name.toLowerCase().includes(normalizedSearch) ??
          false) ||
        (employee?.employee_no.toLowerCase().includes(normalizedSearch) ??
          false)
      );
    });
  }, [employeesById, searchTerm, users]);

  const pageSize = usersQuery.data?.page_size ?? requestedPageSize;
  const hasNextPage = hasNextNumberedPage(usersQuery.data);
  const totalCount = hasClientSearch
    ? filteredUsers.length
    : (usersQuery.data?.total_count ?? null);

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

  const handleStatusChange = (nextValue: string) => {
    const nextStatus: UserStatusFilter = nextValue === 'all' ? 'all' : 'active';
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

  const handleToggleActive = async (user: User, nextActive: boolean) => {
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
    setTogglingUserIds((prev) => [...prev, user.user_id]);
    try {
      await patchUserMutation.mutateAsync({
        userId: user.user_id,
        payload: { is_active: nextActive },
      });
      toast.success(
        `${user.username} marked ${nextActive ? 'active' : 'inactive'}`
      );
    } catch (error) {
      const message = formatApiErrorMessage(
        error,
        'Unable to update user status.'
      );
      toast.error(message, { supportRef: getServerSupportTraceId(error) });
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

  const employeesDirectory: DirectoryQueryStatus = {
    isLoading: isEmployeesLoading || isAllUsersLoading,
    isError: employeesQuery.isError || isAllUsersError,
    isRetrying:
      employeesQuery.isFetching ||
      (needsFullUsersDirectory && allUsersQuery.isFetching),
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
    onRetry: () => {
      void branchesQuery.refetch();
    },
  };

  const queryErrorMessage = usersQuery.isError
    ? formatApiErrorMessage(usersQuery.error, 'Unable to load user accounts.')
    : null;
  const hasActiveFilters =
    hasClientSearch ||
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
    queryErrorMessage,
    querySupportRef: getServerSupportTraceId(usersQuery.error),
    page: requestedPage,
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
    handleBranchChange,
    handleRoleChange,
    handleStatusChange,
    resetFilters,
    handlePageChange,
    handleToggleActive,
  };
}
