import { KeyRound, LogOut } from 'lucide-react';
import { NavLink } from 'react-router-dom';
import { PATHS } from '../routes/paths';
import type { RuntimeMode } from '../types/api';

const activeAction =
  'relative bg-white/[0.11] text-white font-semibold ring-1 ring-white/[0.09] before:absolute before:left-0 before:top-1.5 before:bottom-1.5 before:w-[3px] before:rounded-r-full before:bg-primary';
const inactiveAction =
  'text-sidebar-muted hover:bg-white/[0.06] hover:text-white font-medium';

interface SidebarFooterProps {
  collapsed: boolean;
  username: string;
  role: string;
  runtime: RuntimeMode | null;
  onLogout: () => Promise<void>;
}

export function SidebarFooter({
  collapsed,
  username,
  role,
  runtime,
  onLogout,
}: SidebarFooterProps) {
  const initials = (username.slice(0, 2) || 'U').toUpperCase();
  const row = collapsed
    ? 'mx-auto h-9 w-9 justify-center'
    : 'gap-2.5 px-2.5 py-2';
  const action = `flex items-center rounded-md cursor-pointer text-caption transition-colors duration-150 focus-visible:ring-2 focus-visible:ring-primary/40 focus-visible:outline-none ${row}`;

  return (
    <div
      className={
        collapsed
          ? 'mt-3 flex flex-col items-center gap-1.5 border-t border-white/[0.07] pt-3'
          : 'mx-3.5 mt-3 flex flex-col gap-1 border-t border-white/[0.07] pt-3'
      }
    >
      <div
        className={
          collapsed
            ? 'mb-1 flex items-center justify-center'
            : 'mb-1 flex items-center gap-2.5 rounded-md bg-white/[0.04] p-2 ring-1 ring-white/[0.06]'
        }
      >
        <span
          className="bg-primary/25 text-caption text-primary-soft ring-primary/30 flex h-8 w-8 shrink-0 items-center justify-center rounded-full font-semibold ring-1"
          title={`${username} · ${role}`}
          aria-hidden="true"
        >
          {initials}
        </span>
        <div className={collapsed ? 'sr-only' : 'min-w-0'}>
          <div
            title={username}
            className="text-body-sm truncate font-medium text-white select-text"
          >
            {username}
          </div>
          <span className="text-micro text-sidebar-muted inline-block font-medium">
            {role}
          </span>
        </div>
      </div>

      {runtime === 'Cloud' ? (
        <NavLink
          to={PATHS.CHANGE_PASSWORD}
          title="Change password"
          aria-label="Change password"
          className={({ isActive }) =>
            `${action} ${isActive ? activeAction : inactiveAction}`
          }
        >
          <KeyRound size={15} aria-hidden="true" />
          {!collapsed && 'Change password'}
        </NavLink>
      ) : null}

      <button
        type="button"
        onClick={() => void onLogout()}
        title="Logout"
        aria-label="Logout"
        className={`${action} ${inactiveAction}`}
      >
        <LogOut size={15} aria-hidden="true" />
        {!collapsed && 'Logout'}
      </button>
    </div>
  );
}
