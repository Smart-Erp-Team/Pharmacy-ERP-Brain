import { ArrowLeft } from 'lucide-react';
import { useState } from 'react';
import { Link, Navigate, useLocation, useNavigate } from 'react-router-dom';
import { Badge } from '../../../components/ui/Badge';
import { Card } from '../../../components/ui/Card';
import { ForgeErpLogo } from '../../../components/ui/ForgeErpLogo';
import { PageHeading } from '../../../components/ui/PageHeading';
import { useAuth } from '../../../hooks/useAuth';
import { queryErrorFeedback } from '../../../lib/api/errorFormatting';
import {
  useActivateLocalNodeMutation,
  useLocalNodeStatusQuery,
} from '../../../lib/api/useLocalNode';

import { canAccessEnrolledBranch } from '../../../lib/auth/permissions';
import type { ApiNodeTarget } from '../../../types/ui';
import { ActivateLocalNodeCloudPrompt } from '../components/ActivateLocalNodeCloudPrompt';
import { ActivateLocalNodeEnrolledCard } from '../components/ActivateLocalNodeEnrolledCard';
import { ActivateLocalNodeForm } from '../components/ActivateLocalNodeForm';
import { ActivateLocalNodeReauthorizeCard } from '../components/ActivateLocalNodeReauthorizeCard';
import { ActivateLocalNodeStatusFallback } from '../components/ActivateLocalNodeStatusFallback';
import { ActivateLocalNodeSuccessCard } from '../components/ActivateLocalNodeSuccessCard';
import { ActivateLocalNodeSwitcher } from '../components/ActivateLocalNodeSwitcher';
import { ActivateSetupSteps } from '../components/ActivateSetupSteps';

export interface ActivateBranchPageProps {
  loginPath: string;
  homePath: string;
}

export function ActivateBranchPage({
  loginPath,
  homePath,
}: ActivateBranchPageProps) {
  const { activeNode, switchNode, isAuthenticated, currentUser, hasRole } =
    useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  const isBranchLocal = activeNode === 'branchLocal';
  const statusQuery = useLocalNodeStatusQuery({ enabled: isBranchLocal });
  const activateMutation = useActivateLocalNodeMutation();
  const activationResult = activateMutation.data;
  const [isSwitchingNode, setIsSwitchingNode] = useState(false);
  const [reauthorized, setReauthorized] = useState(false);

  const allowEnrolledStatusView =
    typeof location.state === 'object' &&
    location.state !== null &&
    'allowEnrolledStatusView' in location.state &&
    location.state.allowEnrolledStatusView === true;

  const status = statusQuery.data;
  const statusError = statusQuery.isError
    ? queryErrorFeedback(statusQuery.error, {
        fallbackTitle: 'Unable to reach Branch Terminal',
        fallbackMessage: 'Unable to load Branch Terminal status.',
      })
    : null;
  const isEnrolled = status?.is_enrolled === true;
  const needsReauth = isEnrolled && status?.auth_failed === true;
  const canReauthorize =
    isAuthenticated &&
    hasRole('Admin') &&
    canAccessEnrolledBranch(currentUser, status);

  // Direct visits to /activate-branch on an already enrolled, healthy node redirect cleanly.
  // When auth_failed is true, keep the page mounted so admins can re-authorize in place.
  if (
    isBranchLocal &&
    !statusQuery.isPending &&
    !statusQuery.isError &&
    isEnrolled &&
    !needsReauth &&
    !reauthorized &&
    !activationResult &&
    !allowEnrolledStatusView
  ) {
    return <Navigate to={isAuthenticated ? homePath : loginPath} replace />;
  }
  const handleSwitchNode = async (target: ApiNodeTarget) => {
    if (isSwitchingNode || activateMutation.isPending) return;
    setIsSwitchingNode(true);
    try {
      activateMutation.reset();
      await switchNode(target);
      if (target === 'cloud') navigate(loginPath);
    } finally {
      setIsSwitchingNode(false);
    }
  };

  return (
    <main className="bg-background flex min-h-screen items-center justify-center p-6">
      <div className="w-full max-w-lg">
        <div className="mb-5 flex justify-center sm:justify-start">
          <ForgeErpLogo size={40} />
        </div>
        <PageHeading
          eyebrow="Branch Terminal Setup"
          title="Activate Branch Terminal"
          description="Connect this Branch Terminal to your pharmacy branch and download its catalog, staff, stock, and sales history."
          status={
            <Badge variant={isBranchLocal ? 'info' : 'neutral'} dot>
              {isBranchLocal ? 'Branch Terminal' : 'Central Office'}
            </Badge>
          }
        />

        <ActivateSetupSteps
          currentStep={activationResult || isEnrolled ? 3 : 2}
        />

        <ActivateLocalNodeSwitcher
          activeNode={activeNode}
          disabled={isSwitchingNode || activateMutation.isPending}
          onSelect={(target) => void handleSwitchNode(target)}
        />

        <Card className="mt-4">
          <div className="flex flex-col gap-4 p-5">
            {!isBranchLocal ? (
              <ActivateLocalNodeCloudPrompt
                isSwitching={isSwitchingNode}
                onSwitchToBranchLocal={() =>
                  void handleSwitchNode('branchLocal')
                }
              />
            ) : activationResult ? (
              <ActivateLocalNodeSuccessCard
                result={activationResult}
                isAuthenticated={isAuthenticated}
                loginPath={loginPath}
                homePath={homePath}
              />
            ) : statusQuery.isPending || statusQuery.isError ? (
              <ActivateLocalNodeStatusFallback
                isPending={statusQuery.isPending}
                title={statusError?.title}
                errorMessage={statusError?.message}
                supportRef={statusError?.supportRef}
                isRetryable={statusError?.isRetryable}
                onRetry={() => void statusQuery.refetch()}
              />
            ) : (needsReauth || reauthorized) && status ? (
              <ActivateLocalNodeReauthorizeCard
                status={status}
                isAuthenticated={isAuthenticated}
                canReauthorize={canReauthorize}
                loginPath={loginPath}
                homePath={homePath}
                onReauthorized={() => setReauthorized(true)}
              />
            ) : isEnrolled && status ? (
              <ActivateLocalNodeEnrolledCard
                status={status}
                isAuthenticated={isAuthenticated}
                loginPath={loginPath}
                homePath={homePath}
              />
            ) : (
              <ActivateLocalNodeForm
                defaultCloudBaseUrl={status?.cloud_base_url ?? ''}
                isActivating={activateMutation.isPending}
                onActivate={activateMutation.mutateAsync}
              />
            )}
          </div>
        </Card>

        <div className="mt-4 text-center">
          <Link
            to={loginPath}
            className="text-body-sm text-text-secondary hover:text-primary focus-visible:ring-primary/40 inline-flex items-center gap-1.5 rounded-sm font-medium transition-colors focus-visible:ring-2 focus-visible:outline-none"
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
