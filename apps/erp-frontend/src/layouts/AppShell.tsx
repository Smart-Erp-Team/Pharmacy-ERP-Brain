import { useIsFetching, useQueryClient } from '@tanstack/react-query';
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

const MAX_SWITCH_SETTLE_MS = 1800;

export function AppShell() {
  useSearchShortcut();
  const { logout, isSwitchingNode, activeNode } = useAuth();
  const queryClient = useQueryClient();
  const isFetching = useIsFetching();
  const [settledNode, setSettledNode] = useState(activeNode);
  const isSettlingSwitch = !isSwitchingNode && settledNode !== activeNode;
  const showSwitchOverlay = isSwitchingNode || isSettlingSwitch;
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

  // Keep the switch overlay up after activeNode flips until the new node's active
  // queries finish hydrating so the shell and page never flash skeletons or jump width.
  useEffect(() => {
    if (!isSettlingSwitch) return;

    let rafId: number | null = null;
    let released = false;
    const release = () => {
      if (released) return;
      released = true;
      setSettledNode(activeNode);
    };

    const timerId = window.setTimeout(release, MAX_SWITCH_SETTLE_MS);

    if (isFetching === 0) {
      rafId = window.requestAnimationFrame(() => {
        if (queryClient.isFetching() === 0) {
          rafId = window.requestAnimationFrame(() => {
            if (queryClient.isFetching() === 0) {
              window.clearTimeout(timerId);
              release();
            }
          });
        }
      });
    }

    return () => {
      window.clearTimeout(timerId);
      if (rafId !== null) window.cancelAnimationFrame(rafId);
    };
  }, [isSettlingSwitch, isFetching, activeNode, queryClient]);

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
        showSwitchOverlay ||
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
  }, [loggingOut, showSwitchOverlay]);

  const isBusy = loggingOut || showSwitchOverlay;

  return (
    <>
      {showSwitchOverlay ? (
        <SessionLoading overlay label="Switching workspace..." />
      ) : loggingOut ? (
        <div
          role="status"
          className="bg-background/95 text-title text-text fixed inset-0 z-[60] grid place-items-center backdrop-blur-sm transition-opacity duration-150 motion-reduce:transition-none"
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
