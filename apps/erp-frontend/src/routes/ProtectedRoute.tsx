import type { ReactNode } from 'react';
import { Navigate, Outlet, useLocation } from 'react-router-dom';
import { SessionLoading } from './SessionLoading';
import { SessionRecovery } from './SessionRecovery';
import { useAuthStore } from '../stores/authStore';
import { PATHS } from './paths';

interface ProtectedRouteProps {
  children?: ReactNode;
}

export function ProtectedRoute({ children }: ProtectedRouteProps) {
  const isAuthenticated = useAuthStore((state) => state.isAuthenticated);
  const isInitializing = useAuthStore((state) => state.isInitializing);
  const isSwitchingNode = useAuthStore((state) => state.isSwitchingNode);
  const initError = useAuthStore((state) => state.initError);
  const location = useLocation();

  // Keep current workspace mounted underneath the transition overlay while switching nodes.
  if (isSwitchingNode) {
    return children ? <>{children}</> : <Outlet />;
  }

  if (isInitializing) {
    return <SessionLoading />;
  }

  if (!isAuthenticated) {
    if (initError) {
      return <SessionRecovery initError={initError} />;
    }

    return <Navigate to={PATHS.LOGIN} state={{ from: location }} replace />;
  }

  return children ? <>{children}</> : <Outlet />;
}
