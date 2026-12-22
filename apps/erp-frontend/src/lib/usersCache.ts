/**
 * Pharmacy ERP — Shared Users Cache Keys & Invalidation Helper
 *
 * Shared by `features/employees` (and `features/users` if needed) so employee
 * home branch transfers and deactivations invalidate cached user accounts
 * without cross-feature imports (`STRUCTURE.md §§1, 2, 5`).
 */

import { useQuery, type QueryClient } from '@tanstack/react-query';
import { apiClient } from './api/client';
import { normalizeUser } from './api/identityNormalizers';
import { isPlainRecord } from './api/normalizers';
import {
  buildPaginationQueryParams,
  fetchAllPages,
  parsePagedResult,
} from './api/pagination';
import type { User, UserDtoPagedResult } from '../types/api';

export const USERS_QUERY_KEY = ['users'] as const;

export const ORG_ADMIN_USERS_QUERY_KEY = [
  ...USERS_QUERY_KEY,
  'list',
  { role: 'Admin', include_inactive: false },
] as const;

/**
 * Invalidates all cached user account queries affected by an employee update
 * (e.g., auto-deactivation or home branch transfer).
 */
export async function invalidateUsersQueries(
  queryClient: QueryClient
): Promise<void> {
  await queryClient.invalidateQueries({ queryKey: USERS_QUERY_KEY });
}

async function fetchActiveAdminUsers(): Promise<User[]> {
  return fetchAllPages(async (page, pageSize) => {
    const pagination = buildPaginationQueryParams({
      page,
      page_size: pageSize,
    });
    const { data } = await apiClient.get<UserDtoPagedResult>('/users', {
      params: {
        ...pagination,
        role: 'Admin',
        include_inactive: false,
      },
    });
    return parsePagedResult(data, '/users', (item) =>
      normalizeUser(item, '/users')
    );
  });
}

export interface UseProtectedOrgAdminEmployeeIdsOptions {
  enabled?: boolean;
}

/**
 * Lightweight read-only query loading active Admin accounts under `USERS_QUERY_KEY`
 * so cold-cache visits to `/employees` protect `Admin + BranchScope.ALL` employees
 * without cross-feature imports (`SEC-002`, `STRUCTURE.md §5`).
 */
export function useProtectedOrgAdminEmployeeIdsQuery(
  options: UseProtectedOrgAdminEmployeeIdsOptions = {}
) {
  return useQuery({
    queryKey: ORG_ADMIN_USERS_QUERY_KEY,
    queryFn: fetchActiveAdminUsers,
    enabled: options.enabled ?? true,
    staleTime: 60_000,
    select: (users) => {
      const ids = new Set<string>();
      for (const user of users) {
        if (
          user.role === 'Admin' &&
          user.branch_scope === 'ALL' &&
          user.is_active
        ) {
          ids.add(user.employee_id.toLowerCase());
        }
      }
      return ids;
    },
  });
}

function collectProtectedIdsFromCandidate(
  candidate: unknown,
  target: Set<string>
): void {
  if (!isPlainRecord(candidate)) {
    return;
  }
  const employeeId = candidate.employee_id;
  const role = candidate.role;
  const branchScope = candidate.branch_scope;
  const isActive = candidate.is_active;
  if (
    typeof employeeId === 'string' &&
    employeeId.trim().length > 0 &&
    role === 'Admin' &&
    branchScope === 'ALL' &&
    isActive === true
  ) {
    target.add(employeeId.toLowerCase());
  }
}

/**
 * Scans cached user directory queries (without fetching or importing from
 * `features/users`) to return lowercased `employee_id`s linked to active
 * organization-wide (`Admin` + `ALL`) accounts.
 */
export function getProtectedOrgAdminEmployeeIds(
  queryClient: QueryClient
): Set<string> {
  const protectedIds = new Set<string>();
  const entries = queryClient.getQueriesData<unknown>({
    queryKey: USERS_QUERY_KEY,
  });

  for (const [, data] of entries) {
    if (Array.isArray(data)) {
      for (const item of data) {
        collectProtectedIdsFromCandidate(item, protectedIds);
      }
      continue;
    }
    if (isPlainRecord(data) && Array.isArray(data.items)) {
      for (const item of data.items) {
        collectProtectedIdsFromCandidate(item, protectedIds);
      }
      continue;
    }
    collectProtectedIdsFromCandidate(data, protectedIds);
  }

  return protectedIds;
}
