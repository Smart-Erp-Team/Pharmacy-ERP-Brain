import { ArrowLeft } from 'lucide-react';
import { Link, Navigate } from 'react-router-dom';
import { Badge } from '../../../components/ui/Badge';
import { Card } from '../../../components/ui/Card';
import { ForgeErpLogo } from '../../../components/ui/ForgeErpLogo';
import { PageHeading } from '../../../components/ui/PageHeading';
import { ActivateLocalNodeCloudPrompt } from '../components/ActivateLocalNodeCloudPrompt';
import { ActivateLocalNodeEnrolledCard } from '../components/ActivateLocalNodeEnrolledCard';
import { ActivateLocalNodeForm } from '../components/ActivateLocalNodeForm';
import { ActivateLocalNodeReauthorizeCard } from '../components/ActivateLocalNodeReauthorizeCard';
import { ActivateLocalNodeStatusFallback } from '../components/ActivateLocalNodeStatusFallback';
import { ActivateLocalNodeSuccessCard } from '../components/ActivateLocalNodeSuccessCard';
import { ActivateLocalNodeSwitcher } from '../components/ActivateLocalNodeSwitcher';
import { ActivateSetupSteps } from '../components/ActivateSetupSteps';
import { useActivateBranchState } from '../hooks/useActivateBranchState';

export interface ActivateBranchPageProps {
  loginPath: string;
  homePath: string;
}

export function ActivateBranchPage({
  loginPath,
  homePath,
}: ActivateBranchPageProps) {
  const state = useActivateBranchState(loginPath);

  if (state.shouldRedirectEnrolled) {
    return (
      <Navigate to={state.isAuthenticated ? homePath : loginPath} replace />
    );
  }

  return (
    <main className="bg-background flex min-h-screen items-center justify-center px-4 py-8 sm:p-6">
      <div className="w-full max-w-lg">
        <div className="mb-5 flex justify-center sm:justify-start">
          <ForgeErpLogo size={40} />
        </div>
        <PageHeading
          eyebrow="Branch Terminal Setup"
          title="Activate Branch Terminal"
          description="Connect this Branch Terminal to your pharmacy branch and download its catalog, staff, stock, and sales history."
          status={
            <Badge variant={state.isBranchLocal ? 'info' : 'neutral'} dot>
              {state.isBranchLocal ? 'Branch Terminal' : 'Central Office'}
            </Badge>
          }
        />

        <ActivateSetupSteps
          currentStep={state.activationResult || state.isEnrolled ? 3 : 2}
        />

        <ActivateLocalNodeSwitcher
          activeNode={state.activeNode}
          disabled={state.isSwitchingNode || state.activateMutation.isPending}
          onSelect={(target) => void state.handleSwitchNode(target)}
        />

        <Card className="mt-4">
          <div className="flex flex-col gap-4 p-6">
            {!state.isBranchLocal ? (
              <ActivateLocalNodeCloudPrompt
                isSwitching={state.isSwitchingNode}
                onSwitchToBranchLocal={() =>
                  void state.handleSwitchNode('branchLocal')
                }
              />
            ) : state.activationResult ? (
              <ActivateLocalNodeSuccessCard
                result={state.activationResult}
                isAuthenticated={state.isAuthenticated}
                loginPath={loginPath}
                homePath={homePath}
              />
            ) : state.statusQuery.isPending || state.statusQuery.isError ? (
              <ActivateLocalNodeStatusFallback
                isPending={state.statusQuery.isPending}
                title={state.statusError?.title}
                errorMessage={state.statusError?.message}
                supportRef={state.statusError?.supportRef}
                isRetryable={state.statusError?.isRetryable}
                onRetry={() => void state.statusQuery.refetch()}
              />
            ) : (state.needsReauth || state.reauthorized) && state.status ? (
              <ActivateLocalNodeReauthorizeCard
                status={state.status}
                isAuthenticated={state.isAuthenticated}
                canReauthorize={state.canReauthorize}
                loginPath={loginPath}
                homePath={homePath}
                onReauthorized={() => state.setReauthorized(true)}
              />
            ) : state.isEnrolled && state.status ? (
              <ActivateLocalNodeEnrolledCard
                status={state.status}
                isAuthenticated={state.isAuthenticated}
                loginPath={loginPath}
                homePath={homePath}
              />
            ) : (
              <ActivateLocalNodeForm
                defaultCloudBaseUrl={state.status?.cloud_base_url ?? ''}
                isActivating={state.activateMutation.isPending}
                onActivate={state.activateMutation.mutateAsync}
              />
            )}
          </div>
        </Card>

        <div className="mt-5 text-center">
          <Link
            to={loginPath}
            className="text-body-sm text-text-secondary hover:text-primary focus-visible:ring-primary/30 inline-flex items-center gap-1.5 rounded-sm font-medium transition-colors duration-150 focus-visible:ring-2 focus-visible:outline-none"
          >
            <ArrowLeft
              className="h-3.5 w-3.5"
              strokeWidth={1.75}
              aria-hidden="true"
            />
            Back to sign in
          </Link>
        </div>
      </div>
    </main>
  );
}
