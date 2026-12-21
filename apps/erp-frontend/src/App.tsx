import { useEffect } from 'react';
import { QueryClientProvider } from '@tanstack/react-query';
import { RouterProvider } from 'react-router-dom';
import { toast } from './lib/toast';
import { AppErrorBoundary } from './components/ui/AppErrorBoundary';
import { ToastHost } from './components/ui/ToastHost';
import { PATHS, isExcludedFromRedirect, router } from './routes';
import { queryClient } from './lib/queryClient';
import { tokenStorage } from './lib/auth/tokenStorage';
import {
  registerSessionEndHandler,
  registerSessionUserUpdatedHandler,
} from './lib/auth/sessionEvents';
import { useAuthStore } from './stores/authStore';

export default function App() {
  const initialize = useAuthStore((state) => state.initialize);

  useEffect(() => {
    void initialize();
  }, [initialize]);

  useEffect(() => {
    // The Axios client lives outside React, so it announces the end of a session
    // or a silent refresh user update here and this shell reacts to it.
    registerSessionEndHandler((reason, targetNode) => {
      if (targetNode && tokenStorage.getActiveNode() !== targetNode) {
        return;
      }

      const currentLocation = router.state.location;
      useAuthStore.getState().resetSession(targetNode);

      if (reason === 'expired') {
        toast.error('Your session has expired. Please sign in again.', {
          id: 'session-expired',
        });
        if (!isExcludedFromRedirect(currentLocation.pathname)) {
          void router.navigate(PATHS.LOGIN, {
            replace: true,
            state: {
              from: {
                pathname: currentLocation.pathname,
                search: currentLocation.search,
                hash: currentLocation.hash,
              },
            },
          });
          return;
        }
      }

      void router.navigate(PATHS.LOGIN, { replace: true });
    });

    registerSessionUserUpdatedHandler((user) => {
      useAuthStore.getState().syncCurrentUser(user);
    });

    return () => {
      registerSessionEndHandler(null);
      registerSessionUserUpdatedHandler(null);
    };
  }, []);

  return (
    <QueryClientProvider client={queryClient}>
      <>
        <AppErrorBoundary homePath={PATHS.HOME}>
          <RouterProvider router={router} />
        </AppErrorBoundary>
        <ToastHost />
      </>
    </QueryClientProvider>
  );
}
