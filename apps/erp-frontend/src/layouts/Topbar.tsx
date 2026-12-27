import { PanelLeftClose, PanelLeftOpen } from 'lucide-react';
import { useLocation } from 'react-router-dom';
import { Button } from '../components/ui/Button';
import { useAuth } from '../hooks/useAuth';
import { PATHS, normalizePathname } from '../routes/paths';
import { BranchContextControl } from './BranchContextControl';
import { NAV_GROUPS } from './navItems';
import { WorkspaceStatusPopover } from './WorkspaceStatusPopover';

const links = NAV_GROUPS.flatMap((group) => group.items);

const BRANCH_SCOPED_EXACT_PATHS: ReadonlySet<string> = new Set([
  PATHS.HOME,
  PATHS.SALES_INVOICES,
  PATHS.SALES_RETURNS,
]);

function isBranchScopedPath(pathname: string): boolean {
  return BRANCH_SCOPED_EXACT_PATHS.has(pathname);
}

interface TopbarProps {
  collapsed: boolean;
  onToggle: () => void;
}

export function Topbar({ collapsed, onToggle }: TopbarProps) {
  const { pathname: rawPathname } = useLocation();
  const pathname = normalizePathname(rawPathname);
  const { activeNode } = useAuth();
  const isOrderDetail = pathname.startsWith(PATHS.SALES_ORDERS + '/');
  const title = isOrderDetail
    ? activeNode === 'cloud'
      ? 'Sales & Returns'
      : 'POS'
    : (links.find(
        (item) =>
          item.path === pathname ||
          (item.path !== PATHS.HOME && pathname.startsWith(item.path + '/'))
      )?.label ??
      (pathname === PATHS.SALES_RETURNS ||
      pathname.startsWith(PATHS.SALES_RETURNS + '/')
        ? 'Sales & Returns'
        : pathname === PATHS.BRANCHES
          ? 'Branches'
          : pathname === PATHS.EMPLOYEES
            ? 'Employees'
            : pathname === PATHS.USERS
              ? 'User Accounts'
              : pathname === PATHS.CHANGE_PASSWORD
                ? 'Change password'
                : 'Workspace'));
  const ToggleIcon = collapsed ? PanelLeftOpen : PanelLeftClose;
  const showBranchContext =
    activeNode === 'cloud' && isBranchScopedPath(pathname);

  return (
    <header className="border-border bg-surface/95 @container sticky top-0 z-10 flex h-[64px] shrink-0 items-center justify-between gap-3 border-b px-6 backdrop-blur-sm select-none">
      <div className="flex shrink-0 items-center gap-3">
        <Button
          variant="ghost"
          size="icon"
          aria-label={collapsed ? 'Expand sidebar' : 'Collapse sidebar'}
          aria-expanded={!collapsed}
          aria-controls="workspace-sidebar"
          aria-keyshortcuts="Control+B"
          title="Toggle sidebar (Ctrl+B)"
          onClick={onToggle}
        >
          <ToggleIcon size={18} aria-hidden="true" />
        </Button>
        <span className="bg-border h-5 w-px" aria-hidden="true" />
        <span className="text-title text-text">{title}</span>
      </div>
      <div className="flex min-w-0 items-center gap-2">
        {showBranchContext && <BranchContextControl />}
        <WorkspaceStatusPopover />
      </div>
    </header>
  );
}
