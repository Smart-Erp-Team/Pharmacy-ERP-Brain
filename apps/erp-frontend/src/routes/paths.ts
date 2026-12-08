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
    pathname.includes('\\') ||
    pathname === PATHS.LOGIN ||
    pathname === PATHS.ACTIVATE_BRANCH
  ) {
    return PATHS.HOME;
  }

  const safeSearch = typeof search === 'string' ? search : '';
  const safeHash = typeof hash === 'string' ? hash : '';

  return `${pathname}${safeSearch}${safeHash}`;
};
