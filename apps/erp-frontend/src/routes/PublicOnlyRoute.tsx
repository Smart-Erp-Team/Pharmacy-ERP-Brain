import type { ReactNode } from 'react';
import { Navigate, Outlet, useLocation } from 'react-router-dom';
import { useCapabilitiesQuery } from '../lib/auth/capabilities';
import { useAuthStore } from '../stores/authStore';
import { SessionLoading } from './SessionLoading';
import { SessionRecovery } from './SessionRecovery';
import { resolvePostLoginPath } from './paths';

interface PublicOnlyRouteProps {
  children?: ReactNode;
}

export function PublicOnlyRoute({ children }: PublicOnlyRouteProps) {
  const isAuthenticated = useAuthStore((state) => state.isAuthenticated);
  const isInitializing = useAuthStore((state) => state.isInitializing);
  const initError = useAuthStore((state) => state.initError);
  const currentUser = useAuthStore((state) => state.currentUser);
  const capabilitiesQuery = useCapabilitiesQuery({ enabled: isAuthenticated });
  const location = useLocation();

  if (isInitializing) {
    return <SessionLoading />;
  }

  if (isAuthenticated) {
    const stage = capabilitiesQuery.isError
      ? null
      : (capabilitiesQuery.data?.stage ?? null);
    return (
      <Navigate
        to={resolvePostLoginPath(location.state, {
          runtime: currentUser?.runtime_mode ?? null,
          roles: currentUser ? [currentUser.role] : [],
          scopes: currentUser?.scopes ?? [],
          stage,
        })}
        replace
      />
    );
  }

  if (initError) return <SessionRecovery initError={initError} />;

  return children ? <>{children}</> : <Outlet />;
}
