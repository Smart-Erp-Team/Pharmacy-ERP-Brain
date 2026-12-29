import { matchPath, Outlet, useLocation } from 'react-router-dom';
import { useAuth } from '../hooks/useAuth';
import { useDocumentTitle } from '../hooks/useDocumentTitle';
import { PATHS } from '../routes/paths';
import { NAV_GROUPS } from './navItems';

const titles = [
  ...NAV_GROUPS.flatMap((group) => group.items),
  { path: PATHS.SALES_RETURNS, label: 'Sales & Returns' },
  { path: PATHS.BRANCHES, label: 'Branches' },
  { path: PATHS.EMPLOYEES, label: 'Employees' },
  { path: PATHS.USERS, label: 'User Accounts' },
  { path: PATHS.TEAM, label: 'Team & Branches' },
  { path: PATHS.AUDIT, label: 'Audit & Settings' },
  { path: PATHS.AI, label: 'AI Insights' },
  { path: PATHS.LOGIN, label: 'Sign in' },
  { path: PATHS.ACTIVATE_BRANCH, label: 'Activate Branch' },
  { path: PATHS.BRANCH_ENROLLMENT, label: 'Branch Activation' },
  { path: PATHS.CHANGE_PASSWORD, label: 'Change Password' },
  { path: PATHS.FORBIDDEN, label: '403 Forbidden' },
  { path: PATHS.SALES_ORDER_DETAIL, label: 'Sales Order Details' },
  { path: PATHS.SALES_INVOICE_DETAIL, label: 'Sales Invoice Details' },
  { path: PATHS.SALES_RETURN_DETAIL, label: 'Sales Return Details' },
];

export function RouteTitle() {
  const { pathname } = useLocation();
  const {
    isAuthenticated,
    isInitializing,
    isSwitchingNode,
    initError,
    activeNode,
  } = useAuth();

  let title: string;
  if (pathname === PATHS.HOME && !isAuthenticated) {
    if (initError) {
      title = 'Connection Issue';
    } else if (isInitializing && !isSwitchingNode) {
      title = 'Loading';
    } else {
      title =
        activeNode === 'cloud'
          ? 'Pharmacy Operations'
          : 'Branch Terminal Setup';
    }
  } else {
    title =
      titles.find(({ path }) => matchPath(path, pathname))?.label ??
      '404 Not Found';
  }

  useDocumentTitle(title);
  return <Outlet />;
}
