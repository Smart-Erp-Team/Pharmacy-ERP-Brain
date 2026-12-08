/**
 * Pharmacy ERP — Shared Users Cache Keys & Invalidation Helper
 *
 * Shared by `features/employees` (and `features/users` if needed) so employee
 * home branch transfers and deactivations invalidate cached user accounts
 * without cross-feature imports (`STRUCTURE.md §§1, 2, 5`).
 */

import type { QueryClient } from '@tanstack/react-query';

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
