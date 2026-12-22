import { ArrowLeft } from 'lucide-react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import { ForgeErpLogo } from '../../../components/ui/ForgeErpLogo';
import { useAuth } from '../../../hooks/useAuth';
import { LoginForm } from '../components/LoginForm';
import { LoginNodeSwitcher } from '../components/LoginNodeSwitcher';

export interface LoginPageProps {
  activateBranchPath?: string;
  homePath?: string;
  resolveDestination?: (state: unknown) => string;
}

export function LoginPage({
  activateBranchPath,
  homePath = '/',
  resolveDestination,
}: LoginPageProps) {
  const { activeNode } = useAuth();
  const location = useLocation();
  const navigate = useNavigate();

  const handleSuccess = () => {
    const destination = resolveDestination
      ? resolveDestination(location.state)
      : homePath;
    navigate(destination, { replace: true });
  };

  return (
    <main className="bg-background flex min-h-screen items-center justify-center px-4 py-10">
      <div className="w-full max-w-[400px]">
        <div className="border-border bg-surface rounded-lg border p-6 shadow-md sm:p-8">
          <div className="mb-6 flex flex-col items-center gap-3 text-center">
            <ForgeErpLogo size={40} />
            <div>
              <h1 className="text-display text-text">Sign in</h1>
              <p className="text-body text-text-secondary mt-1">
                Access your pharmacy workspace.
              </p>
            </div>
          </div>
          <LoginNodeSwitcher activateBranchPath={activateBranchPath} />
          <LoginForm onSuccess={handleSuccess} />
        </div>
        {activeNode === 'cloud' && homePath ? (
          <div className="mt-4 text-center">
            <Link
              to={homePath}
              onMouseDown={(event) => event.preventDefault()}
              className="text-body-sm text-text-secondary hover:text-primary focus-visible:ring-primary/40 inline-flex items-center gap-1.5 rounded-sm font-medium transition-colors focus-visible:ring-2 focus-visible:outline-none"
            >
              <ArrowLeft className="h-3.5 w-3.5" aria-hidden="true" />
              Back to home
            </Link>
          </div>
        ) : null}
        <p className="text-caption text-text-muted mt-3 text-center">
          ForgeERP · Secure session access
        </p>
      </div>
    </main>
  );
}

export default LoginPage;
