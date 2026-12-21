import { Suspense, useState } from 'react';
import { Navigate, useLocation, useNavigate } from 'react-router-dom';
import { NotFoundPage } from '../features/errors/pages/NotFoundPage';
import { useAuthStore } from '../stores/authStore';
import { AppShell, LandingPage } from './lazyPages';
import { LocalNodeBootGuard } from './LocalNodeBootGuard';
import { ProtectedRoute } from './ProtectedRoute';
import { PATHS, isKnownWorkspacePath, normalizePathname } from './paths';
import { SessionLoading } from './SessionLoading';
import { SessionRecovery } from './SessionRecovery';

/**
 * Unified workspace entry and persistent shell layout:
 * - At `/` (`PATHS.HOME`): serves public Cloud `LandingPage`, BranchLocal boot
 *   guard, session loading/recovery, or the authenticated `AppShell`.
 * - At unknown `*` routes: shows standalone `NotFoundPage` for unauthenticated
 *   visitors (never bouncing to `/login` or polluting `state.from`), or renders
 *   inside the same persistent `AppShell` for authenticated users.
 * - Across all authenticated routes (including `/`), returns the exact same
 *   React tree so `AppShell` stays mounted without teardown or polling restarts.
 */
export function RootEntryRoute() {
  const activeNode = useAuthStore((state) => state.activeNode);
  const isAuthenticated = useAuthStore((state) => state.isAuthenticated);
  const isInitializing = useAuthStore((state) => state.isInitializing);
  const initError = useAuthStore((state) => state.initError);
  const location = useLocation();
  const navigate = useNavigate();
  const [isActivatingBranch, setIsActivatingBranch] = useState(false);

  const isHomePath = normalizePathname(location.pathname) === PATHS.HOME;
  const isUnknownPath = !isHomePath && !isKnownWorkspacePath(location.pathname);

  // Hold the landing surface mounted while switching to BranchLocal before
  // navigating to /activate-branch, avoiding competing root redirects.
  if (isActivatingBranch && isHomePath) {
    return (
      <Suspense fallback={<SessionLoading label="Loading ForgeERP..." />}>
        <LandingPage
          loginPath={PATHS.LOGIN}
          activateBranchPath={PATHS.ACTIVATE_BRANCH}
          onActivationStateChange={setIsActivatingBranch}
        />
      </Suspense>
    );
  }

  if (isHomePath) {
    if (isInitializing) {
      return <SessionLoading />;
    }

    if (!isAuthenticated) {
      if (initError) {
        return (
          <SessionRecovery
            initError={initError}
            onSignInAgain={() => {
              navigate(PATHS.LOGIN, { replace: true });
            }}
          />
        );
      }

      if (activeNode === 'branchLocal') {
        return (
          <LocalNodeBootGuard>
            <Navigate to={PATHS.LOGIN} replace />
          </LocalNodeBootGuard>
        );
      }

      return (
        <Suspense fallback={<SessionLoading label="Loading ForgeERP..." />}>
          <LandingPage
            loginPath={PATHS.LOGIN}
            activateBranchPath={PATHS.ACTIVATE_BRANCH}
            onActivationStateChange={setIsActivatingBranch}
          />
        </Suspense>
      );
    }
  } else if (isUnknownPath && !isAuthenticated) {
    if (isInitializing) {
      return <SessionLoading />;
    }
    return <NotFoundPage homePath={PATHS.HOME} />;
  }

  return (
    <LocalNodeBootGuard>
      <ProtectedRoute>
        <Suspense fallback={<SessionLoading />}>
          <AppShell />
        </Suspense>
      </ProtectedRoute>
    </LocalNodeBootGuard>
  );
}
