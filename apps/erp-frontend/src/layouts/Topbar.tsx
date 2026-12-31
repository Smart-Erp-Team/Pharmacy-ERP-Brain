import { PanelLeftClose, PanelLeftOpen } from 'lucide-react';
import { useLocation } from 'react-router-dom';
import { Button } from '../components/ui/Button';
import { useAuth } from '../hooks/useAuth';
import { PATHS, normalizePathname } from '../routes/paths';
import { BranchContextControl } from './BranchContextControl';
import { NAV_GROUPS } from './navItems';
import { WorkspaceStatusPopover } from './WorkspaceStatusPopover';

const navEntries = NAV_GROUPS.flatMap((group) =>
  group.items.map((item) => ({ ...item, groupTitle: group.title }))
);

const BRANCH_SCOPED_EXACT_PATHS: ReadonlySet<string> = new Set([
  PATHS.HOME,
  PATHS.SALES_INVOICES,
  PATHS.SALES_RETURNS,
]);

function isBranchScopedPath(pathname: string): boolean {
  return BRANCH_SCOPED_EXACT_PATHS.has(pathname);
}

interface TopbarContext {
  group: string;
  label: string;
}

function resolveTopbarContext(
  pathname: string,
  activeNode: 'cloud' | 'branchLocal'
): TopbarContext {
  if (pathname.startsWith(PATHS.SALES_ORDERS + '/')) {
    return {
      group: 'Sales',
      label: activeNode === 'cloud' ? 'Sales & Returns' : 'POS',
    };
  }
  const matched = navEntries.find(
    (item) =>
      item.path === pathname ||
      (item.path !== PATHS.HOME && pathname.startsWith(item.path + '/'))
  );
  if (matched) {
    return { group: matched.groupTitle, label: matched.label };
  }
  if (
    pathname === PATHS.SALES_RETURNS ||
    pathname.startsWith(PATHS.SALES_RETURNS + '/')
  ) {
    return { group: 'Sales', label: 'Sales & Returns' };
  }
  if (pathname === PATHS.BRANCHES) {
    return { group: 'Management', label: 'Branches' };
  }
  if (pathname === PATHS.EMPLOYEES) {
    return { group: 'Management', label: 'Employees' };
  }
  if (pathname === PATHS.USERS) {
    return { group: 'Management', label: 'User Accounts' };
  }
  if (pathname === PATHS.CHANGE_PASSWORD) {
    return { group: 'Account', label: 'Change password' };
  }
  return { group: 'Workspace', label: 'Workspace' };
}

interface TopbarProps {
  collapsed: boolean;
  onToggle: () => void;
}

export function Topbar({ collapsed, onToggle }: TopbarProps) {
  const { pathname: rawPathname } = useLocation();
  const pathname = normalizePathname(rawPathname);
  const { activeNode } = useAuth();
  const context = resolveTopbarContext(pathname, activeNode);
  const ToggleIcon = collapsed ? PanelLeftOpen : PanelLeftClose;
  const showBranchContext =
    activeNode === 'cloud' && isBranchScopedPath(pathname);

  return (
    <header className="border-border bg-surface/95 @container sticky top-0 z-10 flex h-14 shrink-0 items-center justify-between gap-3 border-b px-4 backdrop-blur-sm select-none sm:px-6">
      <div className="flex min-w-0 items-center gap-2.5">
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
          <ToggleIcon size={17} aria-hidden="true" />
        </Button>
        <span className="bg-border h-4 w-px shrink-0" aria-hidden="true" />
        <div className="text-body-sm flex min-w-0 items-center gap-1.5">
          {context.group !== context.label ? (
            <>
              <span className="text-text-muted hidden truncate sm:inline">
                {context.group}
              </span>
              <span
                className="text-border-strong hidden shrink-0 sm:inline"
                aria-hidden="true"
              >
                /
              </span>
            </>
          ) : null}
          <span className="text-text-secondary truncate font-medium">
            {context.label}
          </span>
        </div>
      </div>
      <div className="flex min-w-0 items-center gap-2.5">
        {showBranchContext && <BranchContextControl />}
        <WorkspaceStatusPopover />
      </div>
    </header>
  );
}
