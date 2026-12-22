/**
 * Pharmacy ERP — Shared Users Cache Keys & Invalidation Helper
 *
 * Shared by `features/employees` (and `features/users` if needed) so employee
 * home branch transfers and deactivations invalidate cached user accounts
 * without cross-feature imports (`STRUCTURE.md §§1, 2, 5`).
 */

import type { QueryClient } from '@tanstack/react-query';
import { isPlainRecord } from './api/normalizers';

export const USERS_QUERY_KEY = ['users'] as const;

/**
 * Invalidates all cached user account queries affected by an employee update
 * (e.g., auto-deactivation or home branch transfer).
 */
export async function invalidateUsersQueries(
  queryClient: QueryClient
): Promise<void> {
  await queryClient.invalidateQueries({ queryKey: USERS_QUERY_KEY });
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
