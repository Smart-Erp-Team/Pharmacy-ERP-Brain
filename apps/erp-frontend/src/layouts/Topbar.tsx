import { useLocation } from 'react-router-dom';
import { useAuth } from '../hooks/useAuth';
import { PATHS } from '../routes/paths';
import { BranchContextControl } from './BranchContextControl';
import { NodeRuntimeControl } from './NodeRuntimeControl';
import { NAV_GROUPS } from './navItems';

/**
 * Top bar (DESIGN.md §3.1): 66px high, surface background, bottom border.
 * It carries the current workspace context, never a hardcoded identity.
 */
export function Topbar() {
  const location = useLocation();
  const { organizationCode } = useAuth();

  const allNavItems = NAV_GROUPS.flatMap((group) => group.items);
  const currentLabel =
    allNavItems.find((item) => item.path === location.pathname)?.label ??
    allNavItems.find(
      (item) =>
        item.path !== PATHS.HOME &&
        location.pathname.startsWith(`${item.path}/`)
    )?.label ??
    'Workspace';

  return (
    <header className="border-border bg-surface flex h-[66px] items-center justify-between border-b px-8 select-none">
      <span className="text-title text-text">{currentLabel}</span>

      <div className="flex items-center gap-3">
        <BranchContextControl />
        <span className="text-body-sm text-text-secondary select-text">
          {organizationCode ?? 'Organization unavailable'}
        </span>
        <NodeRuntimeControl />
      </div>
    </header>
  );
}
