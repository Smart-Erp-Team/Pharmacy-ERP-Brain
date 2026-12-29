import { matchPath } from 'react-router-dom';

/**
 * Pharmacy ERP — Central Route Path Constants
 */

import { hasAllPermissions, hasAnyRole } from '../lib/auth/permissions';
export { resolvePostNodeSwitchPath } from '../lib/routeCompatibility';
import type {
  ErpStage,
  PermissionScope,
  Role,
  RuntimeMode,
} from '../types/api';

export const PATHS = {
  HOME: '/',
  LOGIN: '/login',
  CHANGE_PASSWORD: '/change-password',
  ACTIVATE_BRANCH: '/activate-branch',
  BRANCHES: '/branches',
  BRANCH_ENROLLMENT: '/branch-enrollment',
  EMPLOYEES: '/employees',
  USERS: '/users',
  TEAM: '/team',
  AUDIT: '/audit',
  AI: '/ai',
  PRODUCTS: '/products',
  INVENTORY: '/inventory',
  SALES_ORDERS: '/sales-orders',
  SALES_ORDER_DETAIL: '/sales-orders/:id',
  SALES_INVOICES: '/sales-invoices',
  SALES_INVOICE_DETAIL: '/sales-invoices/:id',
  SALES_RETURNS: '/sales-returns',
  SALES_RETURN_DETAIL: '/sales-returns/:id',
  FORBIDDEN: '/forbidden',
} as const;

export const ROUTE_ALIASES = [
  { from: '/home', to: PATHS.HOME },
  { from: '/dashboard', to: PATHS.HOME },
  { from: '/overview', to: PATHS.HOME },
  { from: '/signin', to: PATHS.LOGIN },
  { from: '/sign-in', to: PATHS.LOGIN },
  { from: '/enroll', to: PATHS.BRANCH_ENROLLMENT },
  { from: '/enrollment', to: PATHS.BRANCH_ENROLLMENT },
  { from: '/activate', to: PATHS.ACTIVATE_BRANCH },
  { from: '/activate-terminal', to: PATHS.ACTIVATE_BRANCH },
] as const;

const EXCLUDED_REDIRECT_PATHS: ReadonlySet<string> = new Set([
  PATHS.LOGIN,
  PATHS.ACTIVATE_BRANCH,
  PATHS.FORBIDDEN,
  PATHS.BRANCH_ENROLLMENT,
]);

const REDIRECTABLE_ROUTE_PATTERNS: readonly string[] = [
  PATHS.HOME,
  PATHS.CHANGE_PASSWORD,
  PATHS.BRANCHES,
  PATHS.EMPLOYEES,
  PATHS.USERS,
  PATHS.TEAM,
  PATHS.AUDIT,
  PATHS.AI,
  PATHS.PRODUCTS,
  PATHS.INVENTORY,
  PATHS.SALES_ORDERS,
  PATHS.SALES_ORDER_DETAIL,
  PATHS.SALES_INVOICES,
  PATHS.SALES_INVOICE_DETAIL,
  PATHS.SALES_RETURNS,
  PATHS.SALES_RETURN_DETAIL,
];

export const normalizePathname = (pathname: string): string => {
  if (pathname === '/') {
    return '/';
  }
  const stripped = pathname.replace(/\/+$/, '');
  return stripped.length > 0 ? stripped : '/';
};

export const isExcludedFromRedirect = (pathname: string): boolean =>
  EXCLUDED_REDIRECT_PATHS.has(normalizePathname(pathname));

const isKnownRedirectPath = (pathname: string): boolean =>
  REDIRECTABLE_ROUTE_PATTERNS.some((pattern) =>
    Boolean(matchPath({ path: pattern, end: true }, pathname))
  );

export const isKnownWorkspacePath = (pathname: string): boolean => {
  const normalized = normalizePathname(pathname);
  return normalized === PATHS.FORBIDDEN || isKnownRedirectPath(normalized);
};

export const buildSalesOrderDetailPath = (id: string): string =>
  `${PATHS.SALES_ORDERS}/${encodeURIComponent(id)}`;

export const buildSalesInvoiceDetailPath = (id: string): string =>
  `${PATHS.SALES_INVOICES}/${encodeURIComponent(id)}`;

export const buildSalesReturnDetailPath = (id: string): string =>
  `${PATHS.SALES_RETURNS}/${encodeURIComponent(id)}`;

const isRecord = (value: unknown): value is Record<string, unknown> =>
  typeof value === 'object' && value !== null;

/**
 * Resolves the post-login destination from a router location state.
 * Only same-origin absolute paths are accepted to prevent open redirects.
 */
export const resolveRedirectPath = (state: unknown): string => {
  if (!isRecord(state) || !isRecord(state.from)) {
    return PATHS.HOME;
  }

  const { pathname, search, hash } = state.from;

  if (
    typeof pathname !== 'string' ||
    !pathname.startsWith('/') ||
    pathname.startsWith('//') ||
    pathname.includes('\\')
  ) {
    return PATHS.HOME;
  }

  const normalizedPathname = normalizePathname(pathname);
  if (
    EXCLUDED_REDIRECT_PATHS.has(normalizedPathname) ||
    !isKnownRedirectPath(normalizedPathname)
  ) {
    return PATHS.HOME;
  }

  const safeSearch = typeof search === 'string' ? search : '';
  const safeHash = typeof hash === 'string' ? hash : '';

  return `${normalizedPathname}${safeSearch}${safeHash}`;
};

export interface PostLoginRouteContext {
  readonly runtime: RuntimeMode | null;
  readonly roles: readonly Role[];
  readonly scopes: readonly PermissionScope[];
  readonly stage?: ErpStage | null;
}

const matchesPattern = (pathname: string, pattern: string): boolean =>
  Boolean(matchPath({ path: pattern, end: true }, pathname));

const canOpenPath = (
  fullPath: string,
  context: PostLoginRouteContext
): boolean => {
  const pathname = normalizePathname(fullPath.split(/[?#]/)[0] ?? '/');
  const { runtime, roles, scopes, stage } = context;

  if (pathname === PATHS.HOME || pathname === PATHS.CHANGE_PASSWORD) {
    return true;
  }
  if (pathname === PATHS.BRANCHES) {
    return true;
  }
  if (pathname === PATHS.EMPLOYEES || pathname === PATHS.USERS) {
    return (
      hasAnyRole(roles, ['Admin']) && hasAllPermissions(scopes, ['user:admin'])
    );
  }
  if (pathname === PATHS.TEAM) {
    return (
      runtime === 'Cloud' &&
      hasAnyRole(roles, ['Admin']) &&
      hasAllPermissions(scopes, ['user:admin'])
    );
  }
  if (pathname === PATHS.AUDIT || pathname === PATHS.AI) {
    return (
      runtime === 'Cloud' &&
      hasAnyRole(roles, ['Admin', 'Pharmacist']) &&
      hasAllPermissions(scopes, ['inventory:read'])
    );
  }
  if (pathname === PATHS.PRODUCTS || pathname === PATHS.INVENTORY) {
    return hasAllPermissions(scopes, ['inventory:read']);
  }
  if (matchesPattern(pathname, PATHS.SALES_ORDERS)) {
    if (runtime === 'Cloud') {
      return false;
    }
    if (stage !== undefined && stage !== null && stage < 2) {
      return false;
    }
    return hasAllPermissions(scopes, ['sales:read']);
  }
  if (
    matchesPattern(pathname, PATHS.SALES_ORDER_DETAIL) ||
    matchesPattern(pathname, PATHS.SALES_INVOICES) ||
    matchesPattern(pathname, PATHS.SALES_INVOICE_DETAIL) ||
    matchesPattern(pathname, PATHS.SALES_RETURNS) ||
    matchesPattern(pathname, PATHS.SALES_RETURN_DETAIL)
  ) {
    if (stage !== undefined && stage !== null && stage < 2) {
      return false;
    }
    return hasAllPermissions(scopes, ['sales:read']);
  }
  return false;
};

/**
 * Resolves the post-login landing path while respecting open-redirect guards,
 * route permissions, and role-first BranchLocal POS routing.
 */
export const resolvePostLoginPath = (
  state: unknown,
  context: PostLoginRouteContext
): string => {
  const candidate = resolveRedirectPath(state);
  if (candidate !== PATHS.HOME && canOpenPath(candidate, context)) {
    return candidate;
  }

  if (
    context.runtime === 'BranchLocal' &&
    hasAnyRole(context.roles, ['Cashier', 'Pharmacist']) &&
    hasAllPermissions(context.scopes, ['sales:read', 'sales:write']) &&
    (context.stage ?? 0) >= 2
  ) {
    return PATHS.SALES_ORDERS;
  }

  return PATHS.HOME;
};
