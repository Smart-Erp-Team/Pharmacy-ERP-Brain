import { NavLink } from 'react-router-dom';
import { PATHS } from '../routes/paths';
import type { NavGroup } from './navItems';

const activeLink =
  'relative bg-white/[0.11] text-white font-semibold ring-1 ring-white/[0.09] before:absolute before:left-0 before:top-1.5 before:bottom-1.5 before:w-[3px] before:rounded-r-full before:bg-primary';
const inactiveLink =
  'text-sidebar-muted hover:bg-white/[0.06] hover:text-white font-medium';

interface SidebarNavGroupProps {
  group: NavGroup;
  collapsed: boolean;
  isPlaceholder: boolean;
  pendingAiCount: number;
  pendingAiLabel: string;
}

export function SidebarNavGroup({
  group,
  collapsed,
  isPlaceholder,
  pendingAiCount,
  pendingAiLabel,
}: SidebarNavGroupProps) {
  const row = collapsed
    ? 'mx-auto h-9 w-9 justify-center'
    : 'gap-2.5 px-2.5 py-2';

  if (isPlaceholder) {
    return (
      <div
        aria-hidden="true"
        className="pointer-events-none invisible flex flex-col gap-0.5 select-none"
      >
        {collapsed ? (
          <div className="mx-3 my-2 border-t border-white/10" />
        ) : (
          <span className="px-2.5 pb-1 text-[11px] font-medium tracking-[0.06em] whitespace-nowrap uppercase">
            {group.title}
          </span>
        )}
        {group.items.map(({ label, path }) => (
          <div
            key={path}
            className={`text-body-sm flex items-center rounded-md whitespace-nowrap ${row}`}
          >
            <span className="h-[17px] w-[17px] shrink-0" />
            {!collapsed && label}
          </div>
        ))}
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-0.5">
      {collapsed ? (
        <div
          aria-hidden="true"
          className="mx-3 my-2 border-t border-white/10"
        />
      ) : (
        <span className="text-sidebar-muted/65 px-2.5 pb-1 text-[11px] font-medium tracking-[0.06em] whitespace-nowrap uppercase">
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
              `group text-body-sm focus-visible:ring-primary/40 flex items-center rounded-md whitespace-nowrap transition-colors duration-150 focus-visible:ring-2 focus-visible:outline-none ${row} ${isActive ? activeLink : inactiveLink}`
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
                          ? 'text-white'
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
                        className="bg-ai/90 ml-auto inline-flex min-w-5 items-center justify-center rounded-full px-1.5 py-0.5 text-[11px] leading-none font-semibold text-white tabular-nums"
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
  );
}
