import { KeyRound, LogOut } from 'lucide-react';
import { NavLink } from 'react-router-dom';
import { ForgeErpLogo } from '../components/ui/ForgeErpLogo';
import { useAuth } from '../hooks/useAuth';
import { useBrainProposalsQuery } from '../lib/api/useBrain';
import { useCapabilitiesQuery } from '../lib/auth/capabilities';
import { canReadBrainInsights } from '../lib/auth/permissions';
import { PATHS } from '../routes/paths';
import { getVisibleNavGroups, NAV_GROUPS } from './navItems';

const activeLink =
  'relative bg-white/10 text-white font-semibold ring-1 ring-white/10 before:absolute before:left-0 before:top-1.5 before:bottom-1.5 before:w-[3px] before:rounded-r-full before:bg-primary';
const inactiveLink =
  'text-sidebar-muted hover:bg-white/6 hover:text-white font-medium';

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
  const initials = (username.slice(0, 2) || 'U').toUpperCase();
  const row = collapsed
    ? 'mx-auto h-10 w-10 justify-center'
    : 'gap-2.5 px-2.5 py-2';
  const action = `flex items-center rounded-md cursor-pointer text-caption focus-visible:ring-2 focus-visible:ring-primary/40 focus-visible:outline-none ${row}`;

  return (
    <aside
      id="workspace-sidebar"
      className={`bg-sidebar fixed top-0 left-0 z-20 flex h-screen flex-col overflow-x-hidden pt-6 pb-4 transition-[width] duration-200 ease-out select-none motion-reduce:transition-none ${collapsed ? 'w-[68px]' : 'w-[248px]'}`}
    >
      <div className={collapsed ? 'self-center' : 'self-start px-5'}>
        <ForgeErpLogo inverse compact={collapsed} />
      </div>
      <nav
        aria-label="Workspace navigation"
        className={`mt-5 flex min-h-0 flex-1 scrollbar-none flex-col overflow-y-auto [mask-image:linear-gradient(to_bottom,transparent_0,black_8px,black_calc(100%-12px),transparent_100%)] py-1 ${collapsed ? 'px-2' : 'gap-5 px-3.5'}`}
      >
        {displayGroups.map(({ group, isPlaceholder }) =>
          isPlaceholder ? (
            <div
              key={`pending-${group.title}`}
              aria-hidden="true"
              className="pointer-events-none invisible flex flex-col gap-0.5 select-none"
            >
              {collapsed ? (
                <div className="mx-3 my-2 border-t border-white/10" />
              ) : (
                <span className="px-2.5 pb-1 text-[10px] font-semibold tracking-[0.08em] whitespace-nowrap uppercase">
                  {group.title}
                </span>
              )}
              {group.items.map(({ label, path }) => (
                <div
                  key={path}
                  className={`flex items-center rounded-md text-[13px] whitespace-nowrap ${row}`}
                >
                  <span className="h-[17px] w-[17px] shrink-0" />
                  {!collapsed && label}
                </div>
              ))}
            </div>
          ) : (
            <div key={group.title} className="flex flex-col gap-0.5">
              {collapsed ? (
                <div
                  aria-hidden="true"
                  className="mx-3 my-2 border-t border-white/10"
                />
              ) : (
                <span className="text-sidebar-muted/70 px-2.5 pb-1 text-[10px] font-semibold tracking-[0.08em] whitespace-nowrap uppercase">
                  {group.title}
                </span>
              )}
              {group.items.map(({ label, path, icon: Icon }) => {
                const isAiItem = path === PATHS.AI;
                const hasAiPending = isAiItem && pendingAiCount > 0;
                return (
                  <NavLink
                    key={path}
                    to={path}
                    aria-label={label}
                    title={collapsed ? label : undefined}
                    className={({ isActive }) =>
                      `group focus-visible:ring-primary/40 flex items-center rounded-md text-[13px] whitespace-nowrap transition-colors focus-visible:ring-2 focus-visible:outline-none ${row} ${isActive ? activeLink : inactiveLink}`
                    }
                  >
                    {({ isActive }) => (
                      <>
                        <span className="relative flex shrink-0 items-center justify-center">
                          <Icon
                            size={17}
                            aria-hidden="true"
                            className={
                              isAiItem
                                ? isActive
                                  ? 'text-ai-soft'
                                  : 'text-ai group-hover:text-ai-soft'
                                : isActive
                                  ? 'text-primary-soft'
                                  : 'text-sidebar-muted/80 group-hover:text-white'
                            }
                          />
                          {collapsed && hasAiPending ? (
                            <span
                              aria-label={`${pendingAiLabel} pending AI approvals`}
                              className="bg-ai ring-sidebar absolute -top-1 -right-1 h-2 w-2 rounded-full ring-2"
                            />
                          ) : null}
                        </span>
                        {!collapsed ? (
                          <>
                            <span className="truncate">{label}</span>
                            {hasAiPending ? (
                              <span
                                aria-label={`${pendingAiLabel} pending AI approvals`}
                                className="bg-ai/90 ml-auto inline-flex min-w-5 items-center justify-center rounded-full px-1.5 py-0.5 text-[10px] leading-none font-bold text-white tabular-nums"
                              >
                                {pendingAiLabel}
                              </span>
                            ) : null}
                          </>
                        ) : null}
                      </>
                    )}
                  </NavLink>
                );
              })}
            </div>
          )
        )}
      </nav>
      <div
        className={
          collapsed
            ? 'mt-3 flex flex-col items-center gap-1'
            : 'mx-3.5 mt-3 rounded-md bg-white/5 p-2'
        }
      >
        <div className="mb-1 flex items-center gap-2 p-1">
          <span
            className="bg-primary/25 text-body-sm text-primary-soft flex h-8 w-8 shrink-0 items-center justify-center rounded-full font-semibold"
            title={username + ' · ' + role}
            aria-hidden="true"
          >
            {initials}
          </span>
          <div className={collapsed ? 'sr-only' : 'min-w-0'}>
            <div
              title={username}
              className="text-body-sm truncate font-semibold text-white select-text"
            >
              {username}
            </div>
            <span className="text-caption text-sidebar-muted rounded-full bg-white/5 px-1.5">
              {role}
            </span>
          </div>
        </div>
        {runtime === 'Cloud' && (
          <NavLink
            to={PATHS.CHANGE_PASSWORD}
            title="Change password"
            aria-label="Change password"
            className={({ isActive }) =>
              action + ' ' + (isActive ? activeLink : inactiveLink)
            }
          >
            <KeyRound size={16} aria-hidden="true" />
            {!collapsed && 'Change password'}
          </NavLink>
        )}
        <button
          type="button"
          onClick={() => void onLogout()}
          title="Logout"
          aria-label="Logout"
          className={action + ' ' + inactiveLink}
        >
          <LogOut size={16} aria-hidden="true" />
          {!collapsed && 'Logout'}
        </button>
      </div>
    </aside>
  );
}
