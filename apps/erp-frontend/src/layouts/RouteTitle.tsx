import { useDocumentTitle } from '../hooks/useDocumentTitle';
import { matchPath, Outlet, useLocation } from 'react-router-dom';
import { PATHS } from '../routes/paths';
import { NAV_GROUPS } from './navItems';

const titles = [
  ...NAV_GROUPS.flatMap((group) => group.items),
  { path: PATHS.LOGIN, label: 'Sign in' },
  { path: PATHS.ACTIVATE_BRANCH, label: 'Activate Branch' },
  { path: PATHS.BRANCH_ENROLLMENT, label: 'Branch Enrollment' },
  { path: PATHS.CHANGE_PASSWORD, label: 'Change Password' },
  { path: PATHS.FORBIDDEN, label: '403 Forbidden' },
  { path: PATHS.SALES_ORDER_DETAIL, label: 'Sales Order Details' },
  { path: PATHS.SALES_INVOICE_DETAIL, label: 'Sales Invoice Details' },
  { path: PATHS.SALES_RETURN_DETAIL, label: 'Sales Return Details' },
];

export function RouteTitle() {
  const { pathname } = useLocation();
  const title =
    titles.find(({ path }) => matchPath(path, pathname))?.label ??
    '404 Not Found';
  useDocumentTitle(title);
  return <Outlet />;
}
