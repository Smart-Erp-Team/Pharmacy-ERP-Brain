import { useEffect, useRef, useState } from 'react';
import { Outlet, useLocation } from 'react-router-dom';
import { isEditableElement } from '../hooks/useBarcodeScanner';
import { useAuth } from '../hooks/useAuth';
import { useSearchShortcut } from '../hooks/useSearchShortcut';
import {
  readSidebarPreference,
  saveSidebarPreference,
} from '../lib/auth/tokenStorage';
import { SessionLoading } from '../routes/SessionLoading';
import { Sidebar } from './Sidebar';
import { Topbar } from './Topbar';

export function AppShell() {
  useSearchShortcut();
  const { logout, isSwitchingNode } = useAuth();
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
        isSwitchingNode ||
        !(event.ctrlKey || event.metaKey) ||
        (event.key.toLowerCase() !== 'b' && event.code !== 'KeyB') ||
        event.shiftKey ||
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
  }, [loggingOut, isSwitchingNode]);

  const isBusy = loggingOut || isSwitchingNode;

  return (
    <>
      {isSwitchingNode ? (
        <SessionLoading overlay label="Switching workspace..." />
      ) : loggingOut ? (
        <div
          role="status"
          className="bg-surface/80 text-title text-text fixed inset-0 z-50 grid place-items-center backdrop-blur-[2px] transition-opacity duration-150 motion-reduce:transition-none"
        >
          Signing out…
        </div>
      ) : null}
      <div
        inert={isBusy}
        aria-busy={isBusy}
        className="bg-background flex min-h-screen w-full"
      >
        <Sidebar collapsed={collapsed} onLogout={handleLogout} />
        <div
          className={`flex min-h-screen min-w-0 flex-1 flex-col transition-[margin-left] duration-200 ease-out motion-reduce:transition-none ${collapsed ? 'ml-[68px]' : 'ml-[248px]'}`}
        >
          <Topbar collapsed={collapsed} onToggle={toggle} />
          <main className="mx-auto w-full max-w-[1440px] min-w-0 px-4 pt-6 pb-12 sm:px-6 lg:px-8 lg:pt-7">
            <Outlet />
          </main>
        </div>
      </div>
    </>
  );
}
