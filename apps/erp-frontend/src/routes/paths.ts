import { matchPath } from 'react-router-dom';

/**
 * Pharmacy ERP — Central Route Path Constants
 */

export const PATHS = {
  HOME: '/',
  LOGIN: '/login',
  CHANGE_PASSWORD: '/change-password',
  ACTIVATE_BRANCH: '/activate-branch',
  BRANCHES: '/branches',
  BRANCH_ENROLLMENT: '/branch-enrollment',
  EMPLOYEES: '/employees',
  USERS: '/users',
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
