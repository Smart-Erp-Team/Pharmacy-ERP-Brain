import { matchPath } from 'react-router-dom';
import type { ApiNodeTarget } from '../types/ui';

const CLOUD_COMPATIBLE_PATTERNS: readonly string[] = [
  '/',
  '/change-password',
  '/branches',
  '/employees',
  '/users',
  '/team',
  '/audit',
  '/ai',
  '/products',
  '/inventory',
  '/sales-orders/:id',
  '/sales-invoices',
  '/sales-invoices/:id',
  '/sales-returns',
  '/sales-returns/:id',
];

const BRANCH_LOCAL_COMPATIBLE_PATTERNS: readonly string[] = [
  '/',
  '/change-password',
  '/branches',
  '/employees',
  '/users',
  '/products',
  '/inventory',
  '/sales-orders',
  '/sales-orders/:id',
  '/sales-invoices',
  '/sales-invoices/:id',
  '/sales-returns',
  '/sales-returns/:id',
];

function normalizePath(pathname: string): string {
  if (pathname === '/') return '/';
  const stripped = pathname.replace(/\/+$/, '');
  return stripped.length > 0 ? stripped : '/';
}

/**
 * Single declarative route-compatibility resolver for `Cloud <-> BranchLocal`
 * workspace switching. Preserves supported routes (including query string) and
 * cleanly falls back to Overview (`/`) when the current route is unsupported in
 * the target runtime (e.g. POS `/sales-orders` -> Cloud, or `/team` / `/audit`
 * -> BranchLocal).
 */
export function resolvePostNodeSwitchPath(
  pathname: string,
  search: string,
  targetNode: ApiNodeTarget
): string {
  const normalized = normalizePath(pathname);
  if (normalized === '/login') {
    return '/login';
  }
  const patterns =
    targetNode === 'cloud'
      ? CLOUD_COMPATIBLE_PATTERNS
      : BRANCH_LOCAL_COMPATIBLE_PATTERNS;

  const isSupported = patterns.some((pattern) =>
    Boolean(matchPath({ path: pattern, end: true }, normalized))
  );
  if (!isSupported) {
    return '/';
  }

  return `${normalized}${search || ''}`;
}
