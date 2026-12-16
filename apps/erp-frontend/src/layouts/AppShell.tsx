import { useEffect, useRef, useState } from 'react';
import { Outlet, useLocation } from 'react-router-dom';
import { isEditableElement } from '../hooks/useBarcodeScanner';
import { useAuth } from '../hooks/useAuth';
import { useSearchShortcut } from '../hooks/useSearchShortcut';
import {
  readSidebarPreference,
  saveSidebarPreference,
} from '../lib/auth/tokenStorage';
import { Sidebar } from './Sidebar';
import { Topbar } from './Topbar';

export function AppShell() {
  useSearchShortcut();
  const { logout } = useAuth();
  const [loggingOut, setLoggingOut] = useState(false);
  const handleLogout = async () => {
    if (loggingOut) return;
    setLoggingOut(true);
    try {
      await logout();
    } finally {
      setLoggingOut(false);
    }
  };
  const { pathname } = useLocation();
  const [collapsed, setCollapsed] = useState(readSidebarPreference);
  const previousCollapsed = useRef(collapsed);
  const toggle = () => setCollapsed((previous) => !previous);

  useEffect(() => {
    if (typeof window !== 'undefined')
      window.scrollTo({ top: 0, behavior: 'instant' });
  }, [pathname]);

  useEffect(() => {
    if (previousCollapsed.current === collapsed) return;
    previousCollapsed.current = collapsed;
    saveSidebarPreference(collapsed);
  }, [collapsed]);

  useEffect(() => {
    const handleKey = (event: KeyboardEvent) => {
      if (
        loggingOut ||
        !event.ctrlKey ||
        (event.key.toLowerCase() !== 'b' && event.code !== 'KeyB') ||
        event.shiftKey ||
        event.metaKey ||
        event.altKey ||
        event.defaultPrevented ||
        event.isComposing ||
        isEditableElement(event.target) ||
        document.querySelector('[role="dialog"], dialog[open]')
      )
        return;
      event.preventDefault();
      if (!event.repeat) setCollapsed((previous) => !previous);
    };
    document.addEventListener('keydown', handleKey);
    return () => document.removeEventListener('keydown', handleKey);
  }, [loggingOut]);

  return (
    <>
      {loggingOut && (
        <div
          role="status"
          className="bg-surface/95 text-title text-text fixed inset-0 z-50 grid place-items-center"
        >
          Signing out…
        </div>
      )}
      <div
        inert={loggingOut}
        aria-busy={loggingOut}
        className="bg-background min-h-screen min-w-[1180px]"
      >
        <Sidebar collapsed={collapsed} onLogout={handleLogout} />
        <div
          className={`flex min-h-screen min-w-0 flex-col transition-[margin-left] duration-200 ease-out motion-reduce:transition-none ${collapsed ? 'ml-[68px]' : 'ml-[248px]'}`}
        >
          <Topbar collapsed={collapsed} onToggle={toggle} />
          <main className="mx-auto w-full max-w-[1440px] px-8 pt-7 pb-12 [@media(max-width:1250px)]:px-[22px]">
            <Outlet />
          </main>
        </div>
      </div>
    </>
  );
}
