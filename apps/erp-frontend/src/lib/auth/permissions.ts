/**
 * Pharmacy ERP — Roles, Scopes, Runtime and Branch Permissions (Stage 1 + Stage 2)
 *
 * The single place where every permission decision is made (skill `routing-auth`).
 * Two authoritative sources come from the flat `CurrentUserDto` (`/auth/me`):
 * - `role`   → who the user is (Admin | Pharmacist | Cashier)
 * - `scopes` → what the user may do (Stage 1 closed 5-scope vocabulary +
 *              Stage 2 `return:read`, `return:write`, and Cloud Org Admin `sync:retry`)
 * Plus the deployment context: `runtime_mode` (Cloud | BranchLocal) and branch scope.
 */

import {
  ERP_RUNTIME_MODES,
  PERMISSION_SCOPES,
  STAGE1_PERMISSION_SCOPES,
  USER_ROLES,
  isUserRole,
} from '../api/normalizers';
import type {
  BranchScope,
  CurrentUser,
  LocalNodeStatus,
  ErpRuntimeMode,
  ErpStage,
  PermissionScope,
  Stage1PermissionScope,
  UserRole,
} from '../../types/api';

export const VALID_ROLES: readonly UserRole[] = USER_ROLES;

export const VALID_RUNTIMES: readonly ErpRuntimeMode[] = ERP_RUNTIME_MODES;

export const STAGE1_VALID_SCOPES: readonly Stage1PermissionScope[] =
  STAGE1_PERMISSION_SCOPES;

export const VALID_SCOPES: readonly PermissionScope[] = PERMISSION_SCOPES;

/**
 * Exact emitted JWT `scopes[]` per role for Stage 1 (closed 5-scope vocabulary,
 * `contracts/FRONTEND.md §3.3`). Preserved verbatim for Stage 1 parity.
 */
export const ROLE_PERMISSIONS: Record<
  UserRole,
  readonly Stage1PermissionScope[]
> = {
  Admin: [
    'user:admin',
    'inventory:read',
    'inventory:write',
    'sales:read',
    'sales:write',
  ],
  Pharmacist: [
    'inventory:read',
    'inventory:write',
    'sales:read',
    'sales:write',
  ],
  Cashier: ['inventory:read', 'sales:read', 'sales:write'],
} as const;

/**
 * Emitted JWT `scopes[]` per role once Stage 2 activates (`contracts/FRONTEND.md §9`).
 * Note: `sync:retry` is emitted exclusively for `Admin` with `branch_scope === 'ALL'`
 * on the `Cloud` runtime (`AH-06`).
 */
export const STAGE2_ROLE_PERMISSIONS: Record<
  UserRole,
  readonly PermissionScope[]
> = {
  Admin: [
    ...ROLE_PERMISSIONS.Admin,
    'return:read',
    'return:write',
    'sync:retry',
  ],
  Pharmacist: [...ROLE_PERMISSIONS.Pharmacist, 'return:read', 'return:write'],
  Cashier: [...ROLE_PERMISSIONS.Cashier, 'return:read', 'return:write'],
} as const;

export interface RolePermissionContext {
  readonly stage?: ErpStage;
  readonly runtime?: ErpRuntimeMode;
  readonly branchScope?: BranchScope;
}

/**
 * Returns the expected emitted JWT scopes for a role given the active stage and
 * optional runtime / branch scope context (`contracts/FRONTEND.md §§3.3, 9`).
 */
export function getExpectedRolePermissions(
  role: UserRole,
  context: RolePermissionContext = {}
): readonly PermissionScope[] {
  const stage = context.stage ?? 1;
  if (stage === 1) {
    return ROLE_PERMISSIONS[role];
  }

  const scopes = [...STAGE2_ROLE_PERMISSIONS[role]];
  if (stage === 3 && role !== 'Cashier') {
    scopes.push('purchasing:read', 'purchasing:write');
    if (role === 'Admin') scopes.push('purchasing:admin');
  }
  return role === 'Admin' &&
    context.runtime === 'Cloud' &&
    context.branchScope === 'ALL'
    ? scopes
    : scopes.filter((scope) => scope !== 'sync:retry');
}

export function isValidRole(role: string): role is UserRole {
  return isUserRole(role);
}

export function hasRole(
  userRoles: readonly UserRole[] | undefined,
  requiredRole: UserRole
): boolean {
  if (!userRoles || userRoles.length === 0) return false;
  return userRoles.includes(requiredRole);
}

export function hasAnyRole(
  userRoles: readonly UserRole[] | undefined,
  requiredRoles: readonly UserRole[]
): boolean {
  if (!userRoles || userRoles.length === 0) return false;
  return requiredRoles.some((role) => userRoles.includes(role));
}

export function hasPermission(
  userScopes: readonly PermissionScope[] | undefined,
  requiredScope: PermissionScope
): boolean {
  if (!userScopes || userScopes.length === 0) return false;
  return userScopes.includes(requiredScope);
}

export function hasAllPermissions(
  userScopes: readonly PermissionScope[] | undefined,
  requiredScopes: readonly PermissionScope[]
): boolean {
  // Nothing is required: the check passes, even without any scope in the session.
  if (requiredScopes.length === 0) {
    return true;
  }

  if (!userScopes || userScopes.length === 0) return false;
  return requiredScopes.every((scope) => userScopes.includes(scope));
}

/**
 * Runtime gate (contracts/FRONTEND.md §2): a route unavailable in the active
 * `ERP_RUNTIME_MODE` returns `404 NOT_FOUND` on the server, so the UI must not
 * offer it.
 */
export function isAllowedRuntime(
  runtime: ErpRuntimeMode | null | undefined,
  allowedRuntimes: readonly ErpRuntimeMode[]
): boolean {
  if (!runtime) return false;
  return allowedRuntimes.includes(runtime);
}

/**
 * Branch gate: `branch_scope = ALL` covers every branch of the organization,
 * `ASSIGNED` covers only the branches listed in `branch_ids`.
 */
export function isAllowedBranch(
  currentUser: CurrentUser | null | undefined,
  branchId: string
): boolean {
  if (!currentUser) return false;
  if (currentUser.branch_scope === 'ALL') return true;
  return currentUser.branch_ids.includes(branchId);
}

/**
 * Stage 2 sales read check (`GET /sales-orders*`, `/sales-invoices*`, `/sales-returns*`).
 * Allowed on both `Cloud` and `BranchLocal` whenever `sales:read` is present.
 */
export function canReadSales(
  scopes: readonly PermissionScope[] | undefined
): boolean {
  return hasPermission(scopes, 'sales:read');
}

/**
 * Stage 2 POS sales-order write check (`POST /sales-orders`, `PUT .../lines`,
 * `POST .../complete`, `POST .../cancel`). Strictly `BranchLocal` + `sales:write`.
 */
export function canWriteSalesOrders(
  runtime: ErpRuntimeMode | null | undefined,
  scopes: readonly PermissionScope[] | undefined
): boolean {
  return (
    isAllowedRuntime(runtime, ['BranchLocal']) &&
    hasPermission(scopes, 'sales:write')
  );
}

/**
 * Stage 2 sales return creation check (`POST /sales-returns`).
 * Strictly `BranchLocal` + `return:write`.
 */
export function canCreateSalesReturn(
  runtime: ErpRuntimeMode | null | undefined,
  scopes: readonly PermissionScope[] | undefined
): boolean {
  return (
    isAllowedRuntime(runtime, ['BranchLocal']) &&
    hasPermission(scopes, 'return:write')
  );
}

/**
 * Stage 2 offline sync retry check (`POST /sync/operations/{operationId}/retry`).
 * Strictly `Cloud` + `Admin` role + `branch_scope === 'ALL'` + `sync:retry` scope.
 */
export function canRetrySync(
  runtime: ErpRuntimeMode | null | undefined,
  currentUser: CurrentUser | null | undefined
): boolean {
  if (!currentUser) return false;
  return (
    isAllowedRuntime(runtime, ['Cloud']) &&
    currentUser.runtime_mode === 'Cloud' &&
    currentUser.role === 'Admin' &&
    currentUser.branch_scope === 'ALL' &&
    hasPermission(currentUser.scopes, 'sync:retry')
  );
}

/**
 * Catalog write gate: strictly `Cloud` + `Admin`/`Pharmacist` + `inventory:write`.
 */
export function canWriteCatalog(
  runtime: ErpRuntimeMode | null | undefined,
  currentUser: CurrentUser | null | undefined
): boolean {
  if (!currentUser) return false;
  return (
    isAllowedRuntime(runtime, ['Cloud']) &&
    hasAnyRole([currentUser.role], ['Admin', 'Pharmacist']) &&
    hasPermission(currentUser.scopes, 'inventory:write')
  );
}

/**
 * BranchLocal manual sync gate: strictly `BranchLocal` + `Admin`/`Pharmacist`.
 */
export function canSyncLocalNode(
  runtime: ErpRuntimeMode | null | undefined,
  currentUser: CurrentUser | null | undefined
): boolean {
  if (!currentUser) return false;
  return (
    isAllowedRuntime(runtime, ['BranchLocal']) &&
    hasAnyRole([currentUser.role], ['Admin', 'Pharmacist'])
  );
}

/**
 * Brain insights/forecasts/recommendations read gate: strictly `Cloud` +
 * `Admin` or `Pharmacist`. Deliberately hidden from Cashiers and BranchLocal.
 */
export function canReadBrainInsights(
  runtime: ErpRuntimeMode | null | undefined,
  currentUser: CurrentUser | null | undefined
): boolean {
  if (!currentUser) return false;
  return (
    isAllowedRuntime(runtime, ['Cloud']) &&
    currentUser.runtime_mode === 'Cloud' &&
    hasAnyRole([currentUser.role], ['Admin', 'Pharmacist'])
  );
}

/**
 * Brain reorder-rule proposal creation/approval gate: strictly `Cloud` +
 * `Admin` or `Pharmacist` + `inventory:write`.
 */
export function canApproveBrainProposals(
  runtime: ErpRuntimeMode | null | undefined,
  currentUser: CurrentUser | null | undefined
): boolean {
  if (!currentUser) return false;
  return (
    isAllowedRuntime(runtime, ['Cloud']) &&
    currentUser.runtime_mode === 'Cloud' &&
    hasAnyRole([currentUser.role], ['Admin', 'Pharmacist']) &&
    hasPermission(currentUser.scopes, 'inventory:write')
  );
}

/**
 * Brain health & admin background jobs gate: strictly `Cloud` + `Admin`.
 */
export function canReadBrainJobs(
  runtime: ErpRuntimeMode | null | undefined,
  currentUser: CurrentUser | null | undefined
): boolean {
  if (!currentUser) return false;
  return (
    isAllowedRuntime(runtime, ['Cloud']) &&
    currentUser.runtime_mode === 'Cloud' &&
    hasRole([currentUser.role], 'Admin')
  );
}

/**
 * Human readable branch scope. Never invents a value: an unknown scope is
 * reported as "Unavailable" (DESIGN.md §8).
 */
export function describeBranchScope(
  branchScope: BranchScope | null | undefined
): string {
  if (branchScope === 'ALL') return 'All branches';
  if (branchScope === 'ASSIGNED') return 'Assigned branches';
  return 'Unavailable';
}

/** Both sync entry points require access to the enrolled organization and branch. */
export function canAccessEnrolledBranch(
  user: CurrentUser | null,
  status: LocalNodeStatus | undefined
) {
  return (
    user?.runtime_mode === 'BranchLocal' &&
    status?.runtime_mode === 'BranchLocal' &&
    status.is_enrolled &&
    status.organization_id === user.organization_id &&
    !!status.branch_id &&
    isAllowedBranch(user, status.branch_id)
  );
}
