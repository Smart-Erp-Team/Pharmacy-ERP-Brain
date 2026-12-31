import { ForgeErpLogo } from '../components/ui/ForgeErpLogo';
import { useAuth } from '../hooks/useAuth';
import { useBrainProposalsQuery } from '../lib/api/useBrain';
import { useCapabilitiesQuery } from '../lib/auth/capabilities';
import { canReadBrainInsights } from '../lib/auth/permissions';
import { getVisibleNavGroups, NAV_GROUPS } from './navItems';
import { SidebarFooter } from './SidebarFooter';
import { SidebarNavGroup } from './SidebarNavGroup';

interface SidebarProps {
  collapsed: boolean;
  onLogout: () => Promise<void>;
}

export function Sidebar({ collapsed, onLogout }: SidebarProps) {
  const { currentUser, runtime, roles, scopes, activeNode } = useAuth();
  const capabilities = useCapabilitiesQuery();
  const showAiPendingBadge =
    activeNode === 'cloud' && canReadBrainInsights(runtime, currentUser);
  const pendingProposalsQuery = useBrainProposalsQuery(
    { status: 'pending', limit: 200 },
    { enabled: showAiPendingBadge }
  );
  const pendingAiCount = pendingProposalsQuery.data?.items.length ?? 0;
  const pendingAiLabel =
    pendingAiCount >= 200 ? '200+' : String(pendingAiCount);
  const stage = capabilities.isError
    ? null
    : (capabilities.data?.stage ?? null);
  const groups = getVisibleNavGroups(NAV_GROUPS, {
    roles,
    scopes,
    runtime,
    stage,
  });
  const showPendingStagePlaceholders =
    capabilities.isPending && !capabilities.isError && stage === null;
  const displayGroups = showPendingStagePlaceholders
    ? getVisibleNavGroups(NAV_GROUPS, { roles, scopes, runtime, stage: 2 }).map(
        (group) => ({
          group,
          isPlaceholder: !groups.some(
            (visible) => visible.title === group.title
          ),
        })
      )
    : groups.map((group) => ({ group, isPlaceholder: false }));
  const username = currentUser?.username?.trim() || 'User';
  const role = currentUser?.role ?? 'Unavailable';

  return (
    <aside
      id="workspace-sidebar"
      className={`bg-sidebar fixed top-0 left-0 z-20 flex h-screen flex-col overflow-x-hidden border-r border-white/[0.06] pt-4 pb-4 transition-[width] duration-200 ease-out select-none motion-reduce:transition-none ${collapsed ? 'w-[68px]' : 'w-[248px]'}`}
    >
      <div
        className={
          collapsed
            ? 'flex justify-center border-b border-white/[0.07] pb-4'
            : 'border-b border-white/[0.07] px-5 pb-4'
        }
      >
        <ForgeErpLogo inverse compact={collapsed} />
      </div>
      <nav
        aria-label="Workspace navigation"
        className={`mt-4 flex min-h-0 flex-1 scrollbar-none flex-col overflow-y-auto [mask-image:linear-gradient(to_bottom,transparent_0,black_8px,black_calc(100%-12px),transparent_100%)] py-1 ${collapsed ? 'gap-1 px-2' : 'gap-5 px-3.5'}`}
      >
        {displayGroups.map(({ group, isPlaceholder }) => (
          <SidebarNavGroup
            key={isPlaceholder ? `pending-${group.title}` : group.title}
            group={group}
            collapsed={collapsed}
            isPlaceholder={isPlaceholder}
            pendingAiCount={pendingAiCount}
            pendingAiLabel={pendingAiLabel}
          />
        ))}
      </nav>
      <SidebarFooter
        collapsed={collapsed}
        username={username}
        role={role}
        runtime={runtime}
        onLogout={onLogout}
      />
    </aside>
  );
}
