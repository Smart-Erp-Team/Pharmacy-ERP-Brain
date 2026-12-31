import { useQueryClient } from '@tanstack/react-query';
import { ArrowLeft, MonitorCheck } from 'lucide-react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import { ForgeErpLogo } from '../../../components/ui/ForgeErpLogo';
import { useAuth } from '../../../hooks/useAuth';
import {
  capabilitiesKeys,
  useCapabilitiesQuery,
} from '../../../lib/auth/capabilities';
import { SessionLoading } from '../../../routes/SessionLoading';
import type { PostLoginRouteContext } from '../../../routes/paths';
import { useAuthStore } from '../../../stores/authStore';
import type { NormalizedCanonicalCapabilities } from '../../../types/api';
import { LoginBrandPanel } from '../components/LoginBrandPanel';
import { LoginForm } from '../components/LoginForm';
import { LoginNodeSwitcher } from '../components/LoginNodeSwitcher';

export interface LoginPageProps {
  activateBranchPath?: string;
  homePath?: string;
  resolveDestination?: (
    state: unknown,
    context?: PostLoginRouteContext
  ) => string;
}

export function LoginPage({
  activateBranchPath,
  homePath = '/',
  resolveDestination,
}: LoginPageProps) {
  const { activeNode, isSwitchingNode } = useAuth();
  const queryClient = useQueryClient();
  const capabilitiesQuery = useCapabilitiesQuery({
    enabled: activeNode === 'branchLocal',
  });
  const location = useLocation();
  const navigate = useNavigate();

  const handleSuccess = () => {
    const user = useAuthStore.getState().currentUser;
    const cachedCaps =
      queryClient.getQueryData<NormalizedCanonicalCapabilities>(
        capabilitiesKeys.all
      );
    const stage =
      cachedCaps?.stage ??
      (capabilitiesQuery.isError
        ? null
        : (capabilitiesQuery.data?.stage ?? null));
    const destination = resolveDestination
      ? resolveDestination(location.state, {
          runtime: user?.runtime_mode ?? null,
          roles: user ? [user.role] : [],
          scopes: user?.scopes ?? [],
          stage,
        })
      : homePath;
    navigate(destination, { replace: true });
  };

  return (
    <>
      {isSwitchingNode ? (
        <SessionLoading overlay label="Switching workspace..." />
      ) : null}
      <div
        inert={isSwitchingNode}
        aria-busy={isSwitchingNode}
        className="bg-background grid min-h-screen w-full grid-cols-1 lg:grid-cols-[minmax(440px,0.92fr)_minmax(0,1.08fr)]"
      >
        <LoginBrandPanel activeNode={activeNode} />

        <main className="flex flex-col items-center justify-center px-4 py-12 sm:px-8">
          <div className="w-full max-w-[420px]">
            <div className="border-border bg-surface rounded-lg border p-7 shadow-sm sm:p-8">
              <div className="mb-6 flex flex-col items-center gap-3 text-center lg:items-start lg:text-left">
                <div className="lg:hidden">
                  <ForgeErpLogo size={40} />
                </div>
                <div>
                  <h1 className="text-display text-text">Sign in</h1>
                  <p className="text-body-sm text-text-secondary mt-1">
                    Access your pharmacy workspace.
                  </p>
                </div>
              </div>

              <LoginForm onSuccess={handleSuccess} />
              <LoginNodeSwitcher />

              {activeNode === 'branchLocal' && activateBranchPath ? (
                <div className="border-border mt-4 flex items-center justify-between gap-2 border-t pt-4">
                  <span className="text-caption text-text-secondary">
                    Setting up a new branch computer?
                  </span>
                  <Link
                    to={activateBranchPath}
                    className="text-caption text-primary hover:text-primary-hover focus-visible:ring-primary/30 inline-flex items-center gap-1.5 rounded-sm font-semibold hover:underline focus-visible:ring-2 focus-visible:outline-none"
                  >
                    <MonitorCheck
                      className="h-3.5 w-3.5"
                      strokeWidth={1.75}
                      aria-hidden="true"
                    />
                    Activate it here.
                  </Link>
                </div>
              ) : null}
            </div>

            {activeNode === 'cloud' && homePath ? (
              <div className="mt-5 text-center">
                <Link
                  to={homePath}
                  onMouseDown={(event) => event.preventDefault()}
                  className="text-body-sm text-text-secondary hover:text-text focus-visible:ring-primary/30 inline-flex items-center gap-1.5 rounded-sm font-medium transition-colors duration-150 focus-visible:ring-2 focus-visible:outline-none"
                >
                  <ArrowLeft
                    className="h-3.5 w-3.5"
                    strokeWidth={1.75}
                    aria-hidden="true"
                  />
                  Back to home
                </Link>
              </div>
            ) : null}

            <p className="text-caption text-text-muted mt-3 text-center">
              ForgeERP · Secure session access
            </p>
          </div>
        </main>
      </div>
    </>
  );
}

export default LoginPage;
