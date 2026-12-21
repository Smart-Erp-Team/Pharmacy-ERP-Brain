import type { ReactNode } from 'react';
import { Navigate, Outlet, useLocation } from 'react-router-dom';
import { useAuthStore } from '../stores/authStore';
import { SessionLoading } from './SessionLoading';
import { SessionRecovery } from './SessionRecovery';
import { resolveRedirectPath } from './paths';

interface PublicOnlyRouteProps {
  children?: ReactNode;
}

export function PublicOnlyRoute({ children }: PublicOnlyRouteProps) {
  const isAuthenticated = useAuthStore((state) => state.isAuthenticated);
  const isInitializing = useAuthStore((state) => state.isInitializing);
  const initError = useAuthStore((state) => state.initError);
  const location = useLocation();

  if (isInitializing) {
    return <SessionLoading />;
  }

  if (isAuthenticated) {
    return <Navigate to={resolveRedirectPath(location.state)} replace />;
  }

  if (initError) return <SessionRecovery initError={initError} />;

  return children ? <>{children}</> : <Outlet />;
}
