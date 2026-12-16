import { Suspense, useState } from 'react';
import { Navigate, useNavigate } from 'react-router-dom';
import { useAuthStore } from '../stores/authStore';
import { AppShell, LandingPage } from './lazyPages';
import { LocalNodeBootGuard } from './LocalNodeBootGuard';
import { PATHS } from './paths';
import { SessionLoading } from './SessionLoading';
import { SessionRecovery } from './SessionRecovery';

/**
 * Runtime-aware root entry at `/` (`PATHS.HOME`):
 * 1. Initializing session -> consistent loading splash.
 * 2. Authenticated user -> LocalNodeBootGuard + AppShell (renders Dashboard via Outlet).
 * 3. Unauthenticated with initError -> SessionRecovery.
 * 4. Unauthenticated on BranchLocal -> LocalNodeBootGuard -> /activate-branch or /login.
 * 5. Unauthenticated on Cloud -> public LandingPage.
 */
export function RootEntryRoute() {
  const activeNode = useAuthStore((state) => state.activeNode);
  const isAuthenticated = useAuthStore((state) => state.isAuthenticated);
  const isInitializing = useAuthStore((state) => state.isInitializing);
  const initError = useAuthStore((state) => state.initError);
  const navigate = useNavigate();
  const [isActivatingBranch, setIsActivatingBranch] = useState(false);

  // Hold the landing surface mounted while switching to BranchLocal before
  // navigating to /activate-branch, avoiding competing root redirects.
  if (isActivatingBranch) {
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

  if (isInitializing) {
    return <SessionLoading />;
  }

  if (isAuthenticated) {
    return (
      <LocalNodeBootGuard>
        <Suspense fallback={<SessionLoading />}>
          <AppShell />
        </Suspense>
      </LocalNodeBootGuard>
    );
  }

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
