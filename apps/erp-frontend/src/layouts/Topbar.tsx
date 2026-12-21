import { PanelLeftClose, PanelLeftOpen } from 'lucide-react';
import { useLocation } from 'react-router-dom';
import { Button } from '../components/ui/Button';
import { PATHS } from '../routes/paths';
import { BranchContextControl } from './BranchContextControl';
import { NodeRuntimeControl } from './NodeRuntimeControl';
import { NAV_GROUPS } from './navItems';

const links = NAV_GROUPS.flatMap((group) => group.items);

const BRANCH_SCOPED_PREFIXES = [
  PATHS.INVENTORY,
  PATHS.SALES_ORDERS,
  PATHS.SALES_INVOICES,
  PATHS.SALES_RETURNS,
] as const;

function isBranchScopedPath(pathname: string): boolean {
  return (
    pathname === PATHS.HOME ||
    BRANCH_SCOPED_PREFIXES.some(
      (prefix) => pathname === prefix || pathname.startsWith(`${prefix}/`)
    )
  );
}

interface TopbarProps {
  collapsed: boolean;
  onToggle: () => void;
}

export function Topbar({ collapsed, onToggle }: TopbarProps) {
  const { pathname } = useLocation();
  const title =
    links.find(
      (item) =>
        item.path === pathname ||
        (item.path !== PATHS.HOME && pathname.startsWith(item.path + '/'))
    )?.label ??
    (pathname === PATHS.CHANGE_PASSWORD ? 'Change password' : 'Workspace');
  const ToggleIcon = collapsed ? PanelLeftOpen : PanelLeftClose;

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
        {isBranchScopedPath(pathname) && <BranchContextControl />}
        <NodeRuntimeControl />
      </div>
    </header>
  );
}
